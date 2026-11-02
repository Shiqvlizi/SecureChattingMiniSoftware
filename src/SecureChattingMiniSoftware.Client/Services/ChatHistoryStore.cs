using System.Security.Cryptography;
using System.Text.Json;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 聊天记录的本地加密存储：每个会话一个文件，用「登录密码 + 每个账号独立随机盐」经 PBKDF2
/// 派生出的 AES-256-GCM 密钥加密，文件格式为 nonce(12) + tag(16) + 密文。
/// 密码和派生密钥都不落盘，只在内存里活到程序退出。
/// </summary>
public sealed class ChatHistoryStore
{
    private const int KeySizeInBytes = 32;
    private const int SaltSizeInBytes = 16;
    private const int NonceSizeInBytes = 12;
    private const int TagSizeInBytes = 16;
    private const int Iterations = 100_000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RootDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SecureChattingMiniSoftware",
        "history");

    private byte[]? _key;
    private string? _userId;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public bool IsUnlocked => _key is not null;

    /// <summary>用登录密码解锁本地记录。返回 false 表示派生/读写失败，此时功能降级为“不落盘”。</summary>
    public bool TryUnlock(string userId, string password)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        try
        {
            Directory.CreateDirectory(RootDirectory);
            var saltPath = Path.Combine(RootDirectory, userId + ".salt");
            var salt = File.Exists(saltPath) ? File.ReadAllBytes(saltPath) : CreateSalt(saltPath);
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySizeInBytes);

            Lock();
            _key = key;
            _userId = userId;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Lock()
    {
        if (_key is not null)
        {
            CryptographicOperations.ZeroMemory(_key);
        }

        _key = null;
        _userId = null;
    }

    /// <summary>读出该账号所有会话的本地记录，key 是联系人用户 ID。</summary>
    public async Task<Dictionary<string, List<ChatMessageItem>>> LoadAsync()
    {
        var conversations = new Dictionary<string, List<ChatMessageItem>>(StringComparer.Ordinal);
        var userDirectory = UserDirectory();
        if (!Directory.Exists(userDirectory))
        {
            return conversations;
        }

        foreach (var file in Directory.EnumerateFiles(userDirectory, "*.bin"))
        {
            try
            {
                var payload = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
                var messages = Decrypt(payload);
                if (messages is { Count: > 0 })
                {
                    conversations[Path.GetFileNameWithoutExtension(file)] = messages;
                }
            }
            catch (CryptographicException)
            {
                // 换了密码或文件被破坏：这一条会话读不出来，其余照常加载。
            }
            catch (JsonException)
            {
                // 同上，坏数据不该拖死整个加载过程。
            }
        }

        return conversations;
    }

    /// <summary>保存一个会话的记录（系统提示不落盘）。写入串行化，避免“发送中→已发送”两次落盘互相踩。</summary>
    public async Task SaveAsync(string contactUserId, IEnumerable<ChatMessageItem> messages)
    {
        var key = _key ?? throw new InvalidOperationException("本地记录未解锁，不能保存。");
        var persistable = messages.Where(message => !message.IsSystem).ToList();
        var plain = JsonSerializer.SerializeToUtf8Bytes(persistable, JsonOptions);

        var nonce = RandomNumberGenerator.GetBytes(NonceSizeInBytes);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSizeInBytes];

        using (var aes = new AesGcm(key, TagSizeInBytes))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        var payload = new byte[nonce.Length + tag.Length + cipher.Length];
        nonce.CopyTo(payload, 0);
        tag.CopyTo(payload, nonce.Length);
        cipher.CopyTo(payload, nonce.Length + tag.Length);

        var userDirectory = UserDirectory();
        Directory.CreateDirectory(userDirectory);

        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(userDirectory, contactUserId + ".bin"), payload).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private List<ChatMessageItem> Decrypt(byte[] payload)
    {
        var key = _key ?? throw new CryptographicException("本地记录未解锁。");
        if (payload.Length <= NonceSizeInBytes + TagSizeInBytes)
        {
            throw new CryptographicException("本地记录文件不完整。");
        }

        var nonce = payload.AsSpan(0, NonceSizeInBytes);
        var tag = payload.AsSpan(NonceSizeInBytes, TagSizeInBytes);
        var cipher = payload.AsSpan(NonceSizeInBytes + TagSizeInBytes);
        var plain = new byte[cipher.Length];

        using (var aes = new AesGcm(key, TagSizeInBytes))
        {
            aes.Decrypt(nonce, cipher, tag, plain);
        }

        return JsonSerializer.Deserialize<List<ChatMessageItem>>(plain, JsonOptions) ?? [];
    }

    private string UserDirectory()
    {
        if (_userId is null)
        {
            throw new InvalidOperationException("本地记录未解锁。");
        }

        return Path.Combine(RootDirectory, _userId);
    }

    private static byte[] CreateSalt(string saltPath)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSizeInBytes);
        File.WriteAllBytes(saltPath, salt);
        return salt;
    }
}
