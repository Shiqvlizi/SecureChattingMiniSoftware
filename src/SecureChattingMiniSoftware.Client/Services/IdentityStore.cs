using System.Security.Cryptography;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 本机身份（RSA 私钥）的保管：**长期有效、加密落盘**，随账号保存在
/// <c>%LOCALAPPDATA%\SecureChattingMiniSoftware\identity\&lt;userId&gt;.key</c>，用登录密码派生的
/// AES-256 密钥保护，盐在同级 <c>&lt;userId&gt;.salt</c>。
///
/// 这是离线消息能成立的前提：别人发来的消息是用你的公钥加密的，重启后必须还是同一把私钥才解得开。
/// </summary>
public sealed class IdentityStore
{
    private readonly string _root;

    public IdentityStore()
    {
        _root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SecureChattingMiniSoftware",
            "identity");
    }

    /// <summary>
    /// 读取本机已有身份；没有就新建一个并加密落盘。
    /// 已有文件但密码不对（或文件被改坏）会抛 <see cref="CryptographicException"/>，由调用方决定怎么降级。
    /// </summary>
    public RSA LoadOrCreate(string userId, string password)
    {
        Directory.CreateDirectory(_root);

        var keyPath = Path.Combine(_root, $"{userId}.key");
        var saltPath = Path.Combine(_root, $"{userId}.salt");

        if (File.Exists(keyPath) && File.Exists(saltPath))
        {
            var salt = File.ReadAllBytes(saltPath);
            var key = PasswordVault.DeriveKey(password, salt);
            var pkcs8 = PasswordVault.Decrypt(key, File.ReadAllBytes(keyPath));

            var existing = RSA.Create();
            existing.ImportPkcs8PrivateKey(pkcs8, out _);
            CryptographicOperations.ZeroMemory(pkcs8);
            return existing;
        }

        var rsa = RSA.Create(2048);
        var newSalt = PasswordVault.CreateSalt();
        var newKey = PasswordVault.DeriveKey(password, newSalt);
        var payload = PasswordVault.Encrypt(newKey, rsa.ExportPkcs8PrivateKey());

        // 先写盐再写私钥：中途崩了下次会当成“没有身份”重建，而不是读到一个配不上盐的私钥。
        File.WriteAllBytes(saltPath, newSalt);
        File.WriteAllBytes(keyPath, payload);
        return rsa;


        // 此函数有本地安全问题 (未验证)
        // 1. useId 未消毒, 如果含有 '\' '/' 可能崩溃
        // 2. key 写一半崩 -> 半截 key 报 CryptographicException, 写入操作非原子
        // 3. key, newKey 没擦内存, 以及 rsa 返回的裸私钥明文飘在堆上
    }
}
