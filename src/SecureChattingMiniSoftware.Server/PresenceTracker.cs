using System.Collections.Concurrent;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 在线状态：按用户计数当前有多少条实时连接（同一账号可能开多个客户端）。
/// 只影响“现在推还是先排队”，不参与鉴权，所以丢了也只是投递策略退化，不会造成越权。
/// </summary>
public sealed class PresenceTracker
{
    private readonly ConcurrentDictionary<string, int> _connections = new(StringComparer.Ordinal);

    public void Add(string userId)
        => _connections.AddOrUpdate(userId, 1, (_, count) => count + 1);

    public void Remove(string userId)
    {
        while (true)
        {
            if (!_connections.TryGetValue(userId, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                if (_connections.TryRemove(new KeyValuePair<string, int>(userId, count)))
                {
                    return;
                }

                continue;
            }

            if (_connections.TryUpdate(userId, count - 1, count))
            {
                return;
            }
        }
    }

    public bool IsOnline(string userId) => _connections.ContainsKey(userId);
}
