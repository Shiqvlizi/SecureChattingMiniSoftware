using System.Security.Cryptography;
using System.Text;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 端到端加密：RSA-OAEP 保护一次性会话密钥，AES-GCM 加密正文。
/// <para>
/// 私钥只活在当前进程内存里，不写盘：退出客户端即销毁，服务端永远拿不到。
/// 代价是重启后无法解密旧密文（当前没有消息持久化，不影响功能）。
/// </para>
/// </summary>
public sealed class CryptoService : IDisposable
{
    private const int AesKeySizeInBytes = 32;   // AES-256
    private const int NonceSizeInBytes = 12;    // GCM 推荐 96 bit
    private const int TagSizeInBytes = 16;      // GCM 认证标签 128 bit
    private const int RsaKeySizeInBits = 2048;

    private readonly RSA _rsa;
    private readonly object _gate = new();

    public CryptoService()
    {
        _rsa = RSA.Create(RsaKeySizeInBits);
        PublicKey = Convert.ToBase64String(_rsa.ExportSubjectPublicKeyInfo());
    }

    /// <summary>本机公钥（Base64 的 SubjectPublicKeyInfo），登录后上传给服务端给其他人取用。</summary>
    public string PublicKey { get; }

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
        var cipherBytes = Convert.FromBase64String(payload.CipherText);
        var nonce = Convert.FromBase64String(payload.Nonce);
        var tag = Convert.FromBase64String(payload.Tag);
        var encryptedKey = Convert.FromBase64String(payload.EncryptedKey);

        byte[]? sessionKey = null;
        try
        {
            lock (_gate)
            {
                sessionKey = _rsa.Decrypt(encryptedKey, RSAEncryptionPadding.OaepSHA256);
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
            _rsa.Dispose();
        }
    }
}
