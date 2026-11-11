using System.Collections.Concurrent;
using System.Text.Json;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 用户数据的唯一入口：内存里一份 ConcurrentDictionary，写操作序列化落盘到 data/users.json。
/// 它不认识 Token、不认识 HTTP，所以换存储（比如上 SQLite）只动这个文件。
/// </summary>
public sealed class UserStore
{
    private readonly ConcurrentDictionary<string, StoredUser> _users = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly string _dataFile;

    public UserStore(IWebHostEnvironment environment)
    {
        var dataDirectory = Path.Combine(environment.ContentRootPath, "data");
        Directory.CreateDirectory(dataDirectory);
        _dataFile = Path.Combine(dataDirectory, "users.json");
        Load();
    }

    public async Task<StoredUser> RegisterAsync(string nickname, string password)
    {
        var userId = UserIds.Create(Exists);
        var user = new StoredUser(userId, nickname, PasswordHasher.Hash(password), DateTimeOffset.UtcNow);
        _users[user.UserId] = user;
        await SaveAsync();
        return user;
    }

    public bool VerifyPassword(string userId, string password)
        => _users.TryGetValue(userId, out var user) && PasswordHasher.Verify(password, user.PasswordHash);

    public bool Exists(string userId) => _users.ContainsKey(userId);

    public string? GetNickname(string userId)
        => _users.TryGetValue(userId, out var user) ? user.Nickname : null;

    public UserProfileResponse? GetProfile(string userId)
        => _users.TryGetValue(userId, out var user)
            ? new UserProfileResponse(user.UserId, user.Nickname, user.PublicKey)
            : null;

    /// <summary>
    /// 按昵称找回账号：昵称不唯一，所以返回列表（按注册时间排序，最多 20 条）。
    /// 只给“忘了唯一 ID”的登录页用，所以不带公钥这类别的信息。
    /// </summary>
    public IReadOnlyList<StoredUser> FindByNickname(string nickname, int limit = 20)
    {
        var target = nickname.Trim();
        if (target.Length == 0)
        {
            return [];
        }

        return _users.Values
            .Where(user => string.Equals(user.Nickname, target, StringComparison.OrdinalIgnoreCase))
            .OrderBy(user => user.CreatedAt)
            .Take(limit)
            .ToArray();
    }

    public async Task<bool> ChangeNicknameAsync(string userId, string newNickname)
    {
        if (!_users.TryGetValue(userId, out var user))
        {
            return false;
        }

        _users[userId] = user with { Nickname = newNickname };
        await SaveAsync();
        return true;
    }

    /// <summary>登录后由客户端上传公钥（覆盖旧的）。私钥始终留在客户端。</summary>
    public async Task<bool> SetPublicKeyAsync(string userId, string publicKey)
    {
        if (!_users.TryGetValue(userId, out var user))
        {
            return false;
        }

        _users[userId] = user with { PublicKey = publicKey };
        await SaveAsync();
        return true;
    }

    private void Load()
    {
        if (!File.Exists(_dataFile))
        {
            return;
        }

        try
        {
            var database = JsonSerializer.Deserialize<UserDatabase>(File.ReadAllText(_dataFile));
            if (database is null)
            {
                return;
            }

            foreach (var (userId, user) in database.Users)
            {
                _users[userId] = user;
            }
        }
        catch (JsonException)
        {
            // 历史数据文件损坏时从空库启动，不要因此让整个服务起不来。
        }
    }

    private async Task SaveAsync()
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var snapshot = new UserDatabase { Users = new Dictionary<string, StoredUser>(_users) };
            await using var stream = File.Create(_dataFile);
            await JsonSerializer.SerializeAsync(stream, snapshot, new JsonSerializerOptions { WriteIndented = true }).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }
}

public sealed record StoredUser(
    string UserId,
    string Nickname,
    string PasswordHash,
    DateTimeOffset CreatedAt,
    string? PublicKey = null);

internal sealed class UserDatabase
{
    public Dictionary<string, StoredUser> Users { get; set; } = new();
}
