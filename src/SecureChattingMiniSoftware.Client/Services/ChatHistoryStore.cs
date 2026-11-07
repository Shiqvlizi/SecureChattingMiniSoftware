using System.Security.Cryptography;
using System.Text.Json;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 聊天记录的本地加密存储：每个会话一个文件，用「登录密码 + 每个账号独立随机盐」派生的 AES-256-GCM
/// 密钥加密（密钥派生与文件格式见 <see cref="PasswordVault"/>）。
/// 密码和派生密钥都不落盘，只在内存里活到程序退出。
/// </summary>
public sealed class ChatHistoryStore
{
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
            var key = PasswordVault.DeriveKey(password, salt);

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
        var payload = PasswordVault.Encrypt(key, plain);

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
        var plain = PasswordVault.Decrypt(key, payload);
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
        var salt = PasswordVault.CreateSalt();
        File.WriteAllBytes(saltPath, salt);
        return salt;
    }
}
