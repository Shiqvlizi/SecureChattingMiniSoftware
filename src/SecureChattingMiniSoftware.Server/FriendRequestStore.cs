using System.Text.Json;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 好友申请（待处理）。和好友关系分开落盘（data/friend-requests.json）：
/// 申请是“临时状态”，好友是“稳定关系”，生命周期不同，改一个不该牵连另一个。
/// </summary>
public sealed class FriendRequestStore
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    /// <summary>target 用户 ID → (申请人 ID → 申请时间)。</summary>
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _byTarget = new(StringComparer.Ordinal);

    private readonly string _dataFile;

    public FriendRequestStore(IWebHostEnvironment environment)
    {
        var dataDirectory = Path.Combine(environment.ContentRootPath, "data");
        Directory.CreateDirectory(dataDirectory);
        _dataFile = Path.Combine(dataDirectory, "friend-requests.json");
        Load();
    }

    public bool Exists(string requesterUserId, string targetUserId)
    {
        lock (_gate)
        {
            return _byTarget.TryGetValue(targetUserId, out var pending) && pending.ContainsKey(requesterUserId);
        }
    }

    public IReadOnlyList<PendingFriendRequest> GetIncoming(string targetUserId)
    {
        lock (_gate)
        {
            if (!_byTarget.TryGetValue(targetUserId, out var pending))
            {
                return [];
            }

            return pending
                .Select(pair => new PendingFriendRequest(pair.Key, pair.Value))
                .OrderBy(request => request.CreatedAt)
                .ToArray();
        }
    }

    /// <summary>幂等：重复申请不报错，返回是否新增了一条。</summary>
    public async Task<bool> AddAsync(string requesterUserId, string targetUserId)
    {
        lock (_gate)
        {
            if (!_byTarget.TryGetValue(targetUserId, out var pending))
            {
                pending = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
                _byTarget[targetUserId] = pending;
            }

            if (!pending.TryAdd(requesterUserId, DateTimeOffset.UtcNow))
            {
                return false;
            }
        }

        await SaveAsync();
        return true;
    }

    public async Task<bool> RemoveAsync(string requesterUserId, string targetUserId)
    {
        lock (_gate)
        {
            if (!_byTarget.TryGetValue(targetUserId, out var pending) || !pending.Remove(requesterUserId))
            {
                return false;
            }

            if (pending.Count == 0)
            {
                _byTarget.Remove(targetUserId);
            }
        }

        await SaveAsync();
        return true;
    }

    private void Load()
    {
        if (!File.Exists(_dataFile))
        {
            return;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<FriendRequestDatabase>(File.ReadAllText(_dataFile));
            if (stored is null)
            {
                return;
            }

            foreach (var (target, pending) in stored.Requests)
            {
                _byTarget[target] = new Dictionary<string, DateTimeOffset>(pending, StringComparer.Ordinal);
            }
        }
        catch (JsonException)
        {
            // 文件损坏就从空申请启动，别让服务起不来。
        }
    }

    private async Task SaveAsync()
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            FriendRequestDatabase snapshot;
            lock (_gate)
            {
                snapshot = new FriendRequestDatabase
                {
                    Requests = _byTarget.ToDictionary(
                        pair => pair.Key,
                        pair => new Dictionary<string, DateTimeOffset>(pair.Value, StringComparer.Ordinal),
                        StringComparer.Ordinal)
                };
            }

            await using var stream = File.Create(_dataFile);
            await JsonSerializer.SerializeAsync(stream, snapshot, new JsonSerializerOptions { WriteIndented = true }).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private sealed class FriendRequestDatabase
    {
        public Dictionary<string, Dictionary<string, DateTimeOffset>> Requests { get; set; } = new();
    }
}

public sealed record PendingFriendRequest(string RequesterUserId, DateTimeOffset CreatedAt);
