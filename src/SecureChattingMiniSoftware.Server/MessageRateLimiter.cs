using System.Collections.Concurrent;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 聊天消息的发送频率限制：同一账号 10 秒内最多 20 条，超了直接拒绝。
/// 和按 IP 的注册/登录限流互补——那条路挡的是爆破，这条挡的是刷屏和误用脚本。
/// 用固定窗口而不是令牌桶：策略一眼能看懂，答辩时也好解释。
/// </summary>
public sealed class MessageRateLimiter
{
    public const int WindowSeconds = 10;
    public const int MaxMessagesPerWindow = 20;

    private static readonly TimeSpan WindowDuration = TimeSpan.FromSeconds(WindowSeconds);
    private static readonly TimeSpan EntryLifetime = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private int _callsSinceSweep;

    /// <summary>拿到一次发送许可；返回 false 表示这一窗口内额度已用完。</summary>
    public bool TryAcquire(string userId)
    {
        var now = DateTimeOffset.UtcNow;
        SweepOccasionally(now);

        var window = _windows.GetOrAdd(userId, _ => new Window(now));
        lock (window)
        {
            if (now - window.Start >= WindowDuration)
            {
                window.Start = now;
                window.Count = 0;
            }

            if (window.Count >= MaxMessagesPerWindow)
            {
                return false;
            }

            window.Count++;
            return true;
        }
    }

    /// <summary>顺手清掉早就过期的条目，别让字典跟着用户数一起长。</summary>
    private void SweepOccasionally(DateTimeOffset now)
    {
        if (Interlocked.Increment(ref _callsSinceSweep) % 1_000 != 0)
        {
            return;
        }

        foreach (var (userId, window) in _windows)
        {
            if (now - window.Start >= EntryLifetime)
            {
                _windows.TryRemove(userId, out _);
            }
        }
    }

    private sealed class Window(DateTimeOffset start)
    {
        public DateTimeOffset Start { get; set; } = start;

        public int Count { get; set; }
    }
}
