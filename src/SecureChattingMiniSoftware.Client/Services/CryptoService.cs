using System.Security.Cryptography;
using System.Text;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 端到端加密：RSA-OAEP 保护一次性会话密钥，AES-GCM 加密正文。
/// <para>
/// 私钥由 <see cref="IdentityStore"/> 加密落盘、随账号长期复用，所以重启后仍然解得开别人发给你的密文
/// （离线消息成立的前提）。私钥始终只在本机，服务端既拿不到私钥也拿不到明文。
/// </para>
/// </summary>
public sealed class CryptoService : IDisposable
{
    private const int AesKeySizeInBytes = 32;   // AES-256
    private const int NonceSizeInBytes = 12;    // GCM 推荐 96 bit
    private const int TagSizeInBytes = 16;      // GCM 认证标签 128 bit
    private const int RsaKeySizeInBits = 2048;

    private readonly IdentityStore _identities;
    private readonly object _gate = new();
    private RSA? _rsa;

    public CryptoService(IdentityStore identities) => _identities = identities;

    public bool IsUnlocked
    {
        get
        {
            lock (_gate)
            {
                return _rsa is not null;
            }
        }
    }

    /// <summary>本机公钥（Base64 的 SubjectPublicKeyInfo），登录解锁后才有值。</summary>
    public string? PublicKey
    {
        get
        {
            lock (_gate)
            {
                return _rsa is null ? null : Convert.ToBase64String(_rsa.ExportSubjectPublicKeyInfo());
            }
        }
    }

    /// <summary>
    /// 用登录密码解锁本机身份（首次登录会生成并加密落盘）。
    /// 返回 false 表示身份文件解不开（密码不符或文件损坏）：此时退化成一把只在本次会话有效的密钥，
    /// 聊天照常可用，但离线消息和旧密文解不开。
    /// </summary>
    public bool TryUnlock(string userId, string password)
    {
        try
        {
            Swap(_identities.LoadOrCreate(userId, password));
            return true;
        }
        catch (CryptographicException)
        {
            Swap(RSA.Create(RsaKeySizeInBits));
            return false;
        }
        catch (IOException)
        {
            Swap(RSA.Create(RsaKeySizeInBits));
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            Swap(RSA.Create(RsaKeySizeInBits));
            return false;
        }
    }

    /// <summary>用接收方公钥加密正文，产出可以直接交给服务端转发（但它看不懂）的信封。</summary>
    public static EncryptedPayload EncryptFor(string recipientPublicKey, string plaintext)
    {
        var sessionKey = RandomNumberGenerator.GetBytes(AesKeySizeInBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeInBytes);
        var tag = new byte[TagSizeInBytes];
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);

        try
        {
            var cipherBytes = new byte[plainBytes.Length];
            using (var aes = new AesGcm(sessionKey, TagSizeInBytes))
            {
                aes.Encrypt(nonce, plainBytes, cipherBytes, tag);
            }

            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(recipientPublicKey), out _);
            var encryptedKey = rsa.Encrypt(sessionKey, RSAEncryptionPadding.OaepSHA256);

            return new EncryptedPayload(
                CipherText: Convert.ToBase64String(cipherBytes),
                EncryptedKey: Convert.ToBase64String(encryptedKey),
                Nonce: Convert.ToBase64String(nonce),
                Tag: Convert.ToBase64String(tag));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sessionKey);
        }
    }

    /// <summary>用本机私钥还原会话密钥并解出正文。密文被篡改或密钥不匹配时会抛异常。</summary>
    public string Decrypt(EncryptedPayload payload)
    {
        RSA rsa;
        lock (_gate)
        {
            rsa = _rsa ?? throw new InvalidOperationException("本机身份尚未解锁，无法解密。");
        }

        var cipherBytes = Convert.FromBase64String(payload.CipherText);
        var nonce = Convert.FromBase64String(payload.Nonce);
        var tag = Convert.FromBase64String(payload.Tag);
        var encryptedKey = Convert.FromBase64String(payload.EncryptedKey);

        byte[]? sessionKey = null;
        try
        {
            lock (_gate)
            {
                sessionKey = rsa.Decrypt(encryptedKey, RSAEncryptionPadding.OaepSHA256);
            }

            var plainBytes = new byte[cipherBytes.Length];
            using (var aes = new AesGcm(sessionKey, TagSizeInBytes))
            {
                aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
            }

            return Encoding.UTF8.GetString(plainBytes);
        }
        finally
        {
            if (sessionKey is not null)
            {
                CryptographicOperations.ZeroMemory(sessionKey);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _rsa?.Dispose();
            _rsa = null;
        }
    }

    /// <summary>退出登录时释放本机身份：内存里的私钥立刻丢掉（加密文件仍留着，下次登录再解）。</summary>
    public void Lock() => Dispose();

    private void Swap(RSA rsa)
    {
        lock (_gate)
        {
            var previous = _rsa;
            _rsa = rsa;
            previous?.Dispose();
        }
    }
}
