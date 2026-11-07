using System.Security.Cryptography;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 本地文件加密的统一入口：用登录密码派生的 AES-256 密钥保护本机数据。
/// 聊天记录和身份私钥都要这么存，所以只写一份——派生参数、文件格式（nonce + tag + 密文）都别各写一遍。
/// </summary>
public static class PasswordVault
{
    public const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Iterations = 100_000;
    private const int KeySize = 32;

    public static byte[] CreateSalt() => RandomNumberGenerator.GetBytes(SaltSize);

    public static byte[] DeriveKey(string password, byte[] salt)
        => Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);

    /// <summary>加密并打包成 nonce(12) + tag(16) + 密文，可直接写文件。</summary>
    public static byte[] Encrypt(byte[] key, ReadOnlySpan<byte> plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, cipher, tag);

        var payload = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(payload, 0);
        tag.CopyTo(payload, NonceSize);
        cipher.CopyTo(payload, NonceSize + TagSize);
        return payload;
    }

    public static byte[] Decrypt(byte[] key, byte[] payload)
    {
        if (payload.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("本地文件格式不正确。");
        }

        var nonce = payload.AsSpan(0, NonceSize);
        var tag = payload.AsSpan(NonceSize, TagSize);
        var cipher = payload.AsSpan(NonceSize + TagSize);
        var plaintext = new byte[cipher.Length];

        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plaintext);
        return plaintext;
    }
}
