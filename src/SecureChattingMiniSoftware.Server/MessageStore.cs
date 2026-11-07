using System.Text.Json;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 离线消息队列：收件人不在线时把**密文信封**先存下来，等他连上来再取走。
/// 服务端依然看不懂内容（只有 cipherText / encryptedKey / nonce / tag）。
/// 投递语义是“取出即删除”：客户端取走后没显示就崩了会丢——课程项目可接受，真要做得上确认机制。
/// </summary>
public sealed class MessageStore
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    /// <summary>收件人 → 待投递消息（按时间顺序）。</summary>
    private readonly Dictionary<string, List<ChatDeliveryMessage>> _pending = new(StringComparer.Ordinal);

    private readonly string _dataFile;

    public MessageStore(IWebHostEnvironment environment)
    {
        var dataDirectory = Path.Combine(environment.ContentRootPath, "data");
        Directory.CreateDirectory(dataDirectory);
        _dataFile = Path.Combine(dataDirectory, "messages.json");
        Load();
    }

    public async Task EnqueueAsync(string toUserId, ChatDeliveryMessage message)
    {
        lock (_gate)
        {
            if (!_pending.TryGetValue(toUserId, out var queue))
            {
                queue = [];
                _pending[toUserId] = queue;
            }

            queue.Add(message);

            // 防止某个永远不上线的账号把文件撑大
            if (queue.Count > ChatLimits.MaxPendingPerUser)
            {
                queue.RemoveRange(0, queue.Count - ChatLimits.MaxPendingPerUser);
            }
        }

        await SaveAsync();
    }

    /// <summary>取走某人的全部待投递消息并清空队列（取出即删除）。</summary>
    public async Task<ChatDeliveryMessage[]> TakeAsync(string userId)
    {
        ChatDeliveryMessage[] taken;
        lock (_gate)
        {
            if (!_pending.TryGetValue(userId, out var queue) || queue.Count == 0)
            {
                return [];
            }

            taken = queue.ToArray();
            _pending.Remove(userId);
        }

        await SaveAsync();
        return taken;
    }

    private void Load()
    {
        if (!File.Exists(_dataFile))
        {
            return;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<MessageDatabase>(File.ReadAllText(_dataFile));
            if (stored is null)
            {
                return;
            }

            foreach (var (userId, queue) in stored.Pending)
            {
                _pending[userId] = queue;
            }
        }
        catch (JsonException)
        {
            // 文件损坏就从空队列开始，别让服务起不来。
        }
    }

    private async Task SaveAsync()
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            MessageDatabase snapshot;
            lock (_gate)
            {
                snapshot = new MessageDatabase
                {
                    Pending = _pending.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value.ToList(),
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

    private sealed class MessageDatabase
    {
        public Dictionary<string, List<ChatDeliveryMessage>> Pending { get; set; } = new();
    }
}
