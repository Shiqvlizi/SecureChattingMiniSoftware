using System.Text.Json;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 好友关系（有向）：A 添加 B，只代表 A 的联系人列表里有 B，不自动建立反向关系。
/// 和用户数据分开落盘（data/friends.json），因为它属于另一个聚合，改起来互不牵连。
/// </summary>
public sealed class FriendStore
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Dictionary<string, HashSet<string>> _byOwner = new(StringComparer.Ordinal);
    private readonly string _dataFile;

    public FriendStore(IWebHostEnvironment environment)
    {
        var dataDirectory = Path.Combine(environment.ContentRootPath, "data");
        Directory.CreateDirectory(dataDirectory);
        _dataFile = Path.Combine(dataDirectory, "friends.json");
        Load();
    }

    public IReadOnlyList<string> GetFriendIds(string ownerUserId)
    {
        lock (_gate)
        {
            return _byOwner.TryGetValue(ownerUserId, out var friends) ? friends.ToArray() : [];
        }
    }

    /// <summary>
    /// 双向都在才算好友。正常流程里同意申请会同时写两条边、删除也会同时删两条，
    /// 所以这个判断等价于“服务端认可的好友关系”；发消息时用它兜底，防止往非好友那里发。
    /// </summary>
    public bool AreFriends(string userA, string userB)
    {
        lock (_gate)
        {
            return _byOwner.TryGetValue(userA, out var a) && a.Contains(userB)
                   && _byOwner.TryGetValue(userB, out var b) && b.Contains(userA);
        }
    }

    /// <summary>幂等：重复添加不报错，返回是否发生了新的写入。</summary>
    public async Task<bool> AddAsync(string ownerUserId, string friendUserId)
    {
        lock (_gate)
        {
            if (!_byOwner.TryGetValue(ownerUserId, out var friends))
            {
                friends = new HashSet<string>(StringComparer.Ordinal);
                _byOwner[ownerUserId] = friends;
            }

            if (!friends.Add(friendUserId))
            {
                return false;
            }
        }

        await SaveAsync();
        return true;
    }

    /// <summary>幂等：删除不存在的关系也返回 true，只是不写盘。</summary>
    public async Task<bool> RemoveAsync(string ownerUserId, string friendUserId)
    {
        lock (_gate)
        {
            if (!_byOwner.TryGetValue(ownerUserId, out var friends) || !friends.Remove(friendUserId))
            {
                return true;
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
            var stored = JsonSerializer.Deserialize<FriendDatabase>(File.ReadAllText(_dataFile));
            if (stored is null)
            {
                return;
            }

            foreach (var (owner, friends) in stored.Friends)
            {
                _byOwner[owner] = new HashSet<string>(friends, StringComparer.Ordinal);
            }
        }
        catch (JsonException)
        {
            // 数据文件损坏时从空关系启动，别因此让服务起不来。
        }
    }

    private async Task SaveAsync()
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            FriendDatabase snapshot;
            lock (_gate)
            {
                snapshot = new FriendDatabase
                {
                    Friends = _byOwner.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal)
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

    private sealed class FriendDatabase
    {
        public Dictionary<string, string[]> Friends { get; set; } = new();
    }
}
