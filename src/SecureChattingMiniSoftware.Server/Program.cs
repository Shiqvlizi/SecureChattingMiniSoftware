using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<UserStore>();
builder.Services.AddSignalR();

var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    Name = "SecureChattingMiniSoftware.Server",
    Status = "Running",
    Tip = "客户端只需要服务器地址和端口。生产环境请使用 HTTPS、限流和防爆破策略。"
}));

app.MapPost("/api/users/register", async (RegisterUserRequest request, UserStore users) =>
{
    if (string.IsNullOrWhiteSpace(request.Nickname))
    {
        return Results.BadRequest(new ApiError("昵称不能为空。"));
    }

    if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 6)
    {
        return Results.BadRequest(new ApiError("用户密码至少需要 6 位。"));
    }

    var user = await users.RegisterAsync(request.Nickname.Trim(), request.Password);
    return Results.Ok(new RegisterUserResponse(user.UserId, user.Nickname));
});

app.MapPost("/api/users/login", async (LoginUserRequest request, UserStore users) =>
{
    var userId = request.UserId.Trim();
    var token = await users.LoginAsync(userId, request.Password);
    return token is null
        ? Results.Unauthorized()
        : Results.Ok(new LoginUserResponse(userId, token, users.GetNickname(userId) ?? userId));
});

app.MapGet("/api/users/{userId}", (string userId, UserStore users) =>
{
    var profile = users.GetProfile(userId.Trim());
    return profile is null ? Results.NotFound() : Results.Ok(profile);
});

app.MapPost("/api/users/nickname", async (ChangeNicknameRequest request, UserStore users) =>
{
    var ok = await users.ChangeNicknameAsync(request.UserId.Trim(), request.SessionToken.Trim(), request.NewNickname.Trim());
    return ok ? Results.Ok() : Results.Unauthorized();
});

// 客户端登录后上传自己的 RSA 公钥（私钥永远不出客户端）。服务端只存公钥，用来给别人加密会话密钥。
app.MapPost("/api/users/public-key", async (PublishPublicKeyRequest request, UserStore users) =>
{
    var ok = await users.SetPublicKeyAsync(request.UserId.Trim(), request.SessionToken.Trim(), request.PublicKey);
    return ok ? Results.Ok() : Results.Unauthorized();
});

app.MapHub<ChatHub>("/chatHub");

app.Run();

public sealed class ChatHub(UserStore users) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        var userId = http?.Request.Query["userId"].ToString();
        var token = http?.Request.Query["token"].ToString();

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token) || !users.IsTokenValid(userId, token))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        await base.OnConnectedAsync();
    }

    /// <summary>
    /// 转发一条已加密的私聊消息。服务端看不懂 payload：拿不到明文，也拿不到 AES 会话密钥。
    /// </summary>
    public async Task SendPrivateMessage(string userId, string token, string toUserId, EncryptedPayload payload)
    {
        if (!users.IsTokenValid(userId, token) || string.IsNullOrWhiteSpace(toUserId) || !IsWellFormed(payload))
        {
            return;
        }

        if (!users.UserExists(toUserId))
        {
            return;
        }

        var nickname = users.GetNickname(userId) ?? userId;
        var message = new ChatDeliveryMessage(userId, nickname, toUserId.Trim(), payload, DateTimeOffset.UtcNow);
        await Clients.Group(UserGroup(toUserId.Trim())).SendAsync("ReceiveMessage", message);
    }

    private static bool IsWellFormed(EncryptedPayload? payload)
        => payload is not null
           && !string.IsNullOrWhiteSpace(payload.CipherText)
           && !string.IsNullOrWhiteSpace(payload.EncryptedKey)
           && !string.IsNullOrWhiteSpace(payload.Nonce)
           && !string.IsNullOrWhiteSpace(payload.Tag);

    private static string UserGroup(string userId) => $"user:{userId}";
}

public sealed class UserStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, string> _sessions = new();
    private readonly string _dataFile;
    private UserDatabase _database = new();

    public UserStore(IWebHostEnvironment environment)
    {
        var dataDir = Path.Combine(environment.ContentRootPath, "data");
        Directory.CreateDirectory(dataDir);
        _dataFile = Path.Combine(dataDir, "users.json");

        if (File.Exists(_dataFile))
        {
            var json = File.ReadAllText(_dataFile);
            _database = JsonSerializer.Deserialize<UserDatabase>(json) ?? new UserDatabase();
        }
    }

    public async Task<StoredUser> RegisterAsync(string nickname, string password)
    {
        var user = new StoredUser(
            UserId: GenerateUserId(),
            Nickname: nickname,
            PasswordHash: PasswordHasher.Hash(password),
            CreatedAt: DateTimeOffset.UtcNow);

        await _gate.WaitAsync();
        try
        {
            _database.Users[user.UserId] = user;
            await SaveAsync();
            return user;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> LoginAsync(string userId, string password)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_database.Users.TryGetValue(userId, out var user) || !PasswordHasher.Verify(password, user.PasswordHash))
            {
                return null;
            }

            var token = GenerateToken();
            _sessions[userId] = token;
            return token;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> ChangeNicknameAsync(string userId, string token, string newNickname)
    {
        if (string.IsNullOrWhiteSpace(newNickname) || !IsTokenValid(userId, token))
        {
            return false;
        }

        await _gate.WaitAsync();
        try
        {
            if (!_database.Users.TryGetValue(userId, out var user))
            {
                return false;
            }

            _database.Users[userId] = user with { Nickname = newNickname };
            await SaveAsync();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool IsTokenValid(string userId, string token)
    {
        return _sessions.TryGetValue(userId, out var savedToken)
            && CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(savedToken),
                System.Text.Encoding.UTF8.GetBytes(token));
    }

    public string? GetNickname(string userId)
    {
        return _database.Users.TryGetValue(userId, out var user) ? user.Nickname : null;
    }

    public bool UserExists(string userId)
    {
        return _database.Users.ContainsKey(userId);
    }

    public UserProfileResponse? GetProfile(string userId)
    {
        return _database.Users.TryGetValue(userId, out var user)
            ? new UserProfileResponse(user.UserId, user.Nickname, user.PublicKey)
            : null;
    }

    /// <summary>登录后由客户端上传公钥（覆盖旧的）。私钥始终留在客户端，服务端拿不到。</summary>
    public async Task<bool> SetPublicKeyAsync(string userId, string token, string publicKey)
    {
        if (string.IsNullOrWhiteSpace(publicKey) || !IsTokenValid(userId, token))
        {
            return false;
        }

        await _gate.WaitAsync();
        try
        {
            if (!_database.Users.TryGetValue(userId, out var user))
            {
                return false;
            }

            _database.Users[userId] = user with { PublicKey = publicKey };
            await SaveAsync();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveAsync()
    {
        await using var stream = File.Create(_dataFile);
        await JsonSerializer.SerializeAsync(stream, _database, new JsonSerializerOptions { WriteIndented = true });
    }

    private static string GenerateUserId()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string GenerateToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes);
    }
}

public static class PasswordHasher
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        Span<byte> salt = stackalloc byte[SaltSize];
        RandomNumberGenerator.Fill(salt);

        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"PBKDF2-SHA256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string encodedHash)
    {
        var parts = encodedHash.Split('$');
        if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations))
        {
            return false;
        }

        var salt = Convert.FromBase64String(parts[2]);
        var expectedHash = Convert.FromBase64String(parts[3]);
        var actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expectedHash.Length);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }
}

public sealed class UserDatabase
{
    public Dictionary<string, StoredUser> Users { get; set; } = [];
}

public sealed record StoredUser(string UserId, string Nickname, string PasswordHash, DateTimeOffset CreatedAt, string? PublicKey = null);
public sealed record RegisterUserRequest(string Nickname, string Password);
public sealed record RegisterUserResponse(string UserId, string Nickname);
public sealed record LoginUserRequest(string UserId, string Password);
public sealed record LoginUserResponse(string UserId, string SessionToken, string Nickname);
public sealed record UserProfileResponse(string UserId, string Nickname, string? PublicKey);
public sealed record ChangeNicknameRequest(string UserId, string SessionToken, string NewNickname);
public sealed record PublishPublicKeyRequest(string UserId, string SessionToken, string PublicKey);
public sealed record ApiError(string Message);

/// <summary>
/// 一条加密消息的信封。服务端只负责转发这四个字段，看不懂内容：
/// CipherText = AES-GCM 密文，EncryptedKey = 用接收方 RSA 公钥加密的 AES 会话密钥，
/// Nonce / Tag = AES-GCM 所需参数。全部为 Base64。
/// </summary>
public sealed record EncryptedPayload(string CipherText, string EncryptedKey, string Nonce, string Tag);

public sealed record ChatDeliveryMessage(
    string FromUserId,
    string FromNickname,
    string ToUserId,
    EncryptedPayload Payload,
    DateTimeOffset SentAt);
