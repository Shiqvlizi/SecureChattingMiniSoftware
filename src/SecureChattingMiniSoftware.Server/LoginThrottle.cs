using System.Collections.Concurrent;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 账号维度的登录失败锁定：同一个用户连续失败 5 次，锁 5 分钟。
/// 和按 IP 的限流互补——IP 限流挡扫描，这个挡定向撞库（换 IP 也绕不过去）。
/// </summary>
public sealed class LoginThrottle
{
    private const int MaxConsecutiveFailures = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public bool IsLocked(string userId, out TimeSpan remaining)
    {
        remaining = TimeSpan.Zero;
        if (!_entries.TryGetValue(userId, out var entry) || entry.LockedUntil is null)
        {
            return false;
        }

        var left = entry.LockedUntil.Value - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            _entries.TryRemove(userId, out _);
            return false;
        }

        remaining = left;
        return true;
    }

    public void RecordFailure(string userId)
    {
        _entries.AddOrUpdate(
            userId,
            _ => new Entry(1, null),
            (_, existing) =>
            {
                var failures = existing.Failures + 1;
                return failures >= MaxConsecutiveFailures
                    ? new Entry(failures, DateTimeOffset.UtcNow + LockDuration)
                    : existing with { Failures = failures };
            });
    }

    public void Reset(string userId) => _entries.TryRemove(userId, out _);

    private readonly record struct Entry(int Failures, DateTimeOffset? LockedUntil);
}
