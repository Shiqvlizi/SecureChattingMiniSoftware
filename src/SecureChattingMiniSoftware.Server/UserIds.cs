using System.Security.Cryptography;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 用户唯一 ID 的生成与规范化。
/// <para>
/// 新账号用 10 位十进制数字（好念、好抄、好截图）；历史账号是 16 位十六进制，**仍然完全可用**——
/// 所有查找路径对格式没有任何假设，只做 trim + 小写规范化（老 ID 可能被输入成大写）。
/// </para>
/// </summary>
public static class UserIds
{
    /// <summary>新 ID 的位数。10 位数字在课程项目规模下足够，且短到可以口头念。</summary>
    private const int DigitCount = 10;

    /// <summary>理论上撞不到；撞了就换一个，避免无限循环。</summary>
    private const int MaxAttempts = 32;

    public static string Create(Func<string, bool> exists)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var candidate = NextDigits();
            if (!exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("无法生成唯一的用户 ID，请稍后重试。");
    }

    /// <summary>所有入口统一走这里：去空格 + 小写。十进制 ID 不受影响，十六进制老 ID 大小写都能认。</summary>
    public static string Normalize(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant();

    private static string NextDigits()
    {
        Span<char> buffer = stackalloc char[DigitCount];

        // 首位 1-9，避免前导零导致看起来像少一位
        buffer[0] = (char)('1' + RandomNumberGenerator.GetInt32(9));
        for (var i = 1; i < DigitCount; i++)
        {
            buffer[i] = (char)('0' + RandomNumberGenerator.GetInt32(10));
        }

        return new string(buffer);
    }
}
