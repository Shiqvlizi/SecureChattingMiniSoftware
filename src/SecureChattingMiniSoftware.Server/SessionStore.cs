using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 会话 Token 的唯一归属地：只存内存，服务端重启即全部失效；带 12 小时 TTL。
/// 和用户数据分开，是因为两者生命周期完全不同（Token 本来就不该落盘）。
/// </summary>
public sealed class SessionStore
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);

    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);

    public string Create(string userId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        _sessions[userId] = new Session(token, DateTimeOffset.UtcNow + SessionLifetime);
        return token;
    }

    public bool IsValid(string userId, string token)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (!_sessions.TryGetValue(userId, out var session))
        {
            return false;
        }

        if (session.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _sessions.TryRemove(userId, out _);
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(session.Token),
            Encoding.UTF8.GetBytes(token));
    }

    private readonly record struct Session(string Token, DateTimeOffset ExpiresAt);
}
