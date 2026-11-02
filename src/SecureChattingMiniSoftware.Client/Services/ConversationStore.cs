using System.Collections.ObjectModel;
using System.Security.Cryptography;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 会话上下文：按联系人分组的内存消息集合，以及本地加密记录的读写。
/// 抽出来的理由：ViewModel 该管界面状态和命令编排，不该同时管字典容器和落盘细节；
/// 这里也没有任何 UI 类型，所以「一个联系人一份消息列表」这件事可以独立演进（比如以后换成消息窗口分页）。
/// </summary>
public sealed class ConversationStore(ChatHistoryStore history)
{
    private readonly Dictionary<string, ObservableCollection<ChatMessageItem>> _conversations = new(StringComparer.Ordinal);

    public bool CanPersist => history.IsUnlocked;

    public ObservableCollection<ChatMessageItem> Get(string contactUserId)
    {
        if (!_conversations.TryGetValue(contactUserId, out var conversation))
        {
            conversation = new ObservableCollection<ChatMessageItem>();
            _conversations[contactUserId] = conversation;
        }

        return conversation;
    }

    public void Reset() => _conversations.Clear();

    /// <summary>从本地加密记录恢复所有会话，返回恢复出来的联系人 ID（调用方据此补齐联系人信息）。</summary>
    public async Task<IReadOnlyCollection<string>> RestoreAsync()
    {
        if (!history.IsUnlocked)
        {
            return [];
        }

        var saved = await history.LoadAsync().ConfigureAwait(false);
        foreach (var (contactUserId, items) in saved)
        {
            var conversation = Get(contactUserId);
            foreach (var item in items)
            {
                conversation.Add(item);
            }
        }

        return saved.Keys.ToArray();
    }

    /// <summary>追加一条消息；系统提示和“未解锁”状态下不落盘，落盘失败也不打扰用户。</summary>
    public void Append(string contactUserId, ChatMessageItem message)
    {
        Get(contactUserId).Add(message);

        if (message.IsSystem || !history.IsUnlocked)
        {
            return;
        }

        _ = SaveAsync(contactUserId);

        async Task SaveAsync(string userId)
        {
            try
            {
                await history.SaveAsync(userId, Get(userId)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
            {
                // 磁盘/权限问题：静默降级，下次消息再试。
            }
        }
    }
}
