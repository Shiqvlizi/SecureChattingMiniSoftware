using System.Collections.ObjectModel;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureChattingMiniSoftware.Models;
using SecureChattingMiniSoftware.Services;

namespace SecureChattingMiniSoftware.ViewModels;

/// <summary>
/// 聊天页 ViewModel：联系人（从服务端好友关系加载）、会话切换、加好友、发消息、本地加密记录。
/// 网络与加密细节都在 ServerApi / ChatConnection / ChatHistoryStore / CryptoService 里，这里只做编排。
/// </summary>
public partial class ChatViewModel : ObservableObject
{
    /// <summary>单条消息明文上限，和服务端 ChatLimits 的密文上限对应（4000 字 → Base64 密文约 5.4K）。</summary>
    private const int MaxMessageLength = 4000;

    private readonly ServerApi _api;
    private readonly ChatConnection _connection;
    private readonly CryptoService _crypto;
    private readonly ChatHistoryStore _history;
    private readonly Dictionary<string, ObservableCollection<ChatMessageItem>> _conversations = new();

    private Session? _session;

    [ObservableProperty]
    private string _nickname = string.Empty;

    [ObservableProperty]
    private string _userId = string.Empty;

    [ObservableProperty]
    private string _connectionStatus = "未连接";

    [ObservableProperty]
    private string _friendLookupId = string.Empty;

    [ObservableProperty]
    private string _friendStatus = "登录后可以按好友唯一 ID 添加联系人。";

    [ObservableProperty]
    private ObservableCollection<ContactItem> _contacts = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private ContactItem? _selectedContact;

    [ObservableProperty]
    private string _chatTitle = "未选择联系人";

    [ObservableProperty]
    private string _chatSubtitle = "从左侧选择好友开始聊天";

    [ObservableProperty]
    private ObservableCollection<ChatMessageItem> _messages = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _outgoingMessage = string.Empty;

    public ChatViewModel(
        ServerApi api,
        ChatConnection connection,
        CryptoService crypto,
        ChatHistoryStore history)
    {
        _api = api;
        _connection = connection;
        _crypto = crypto;
        _history = history;
        _connection.MessageReceived += OnMessageReceived;
        _connection.StateChanged += OnConnectionStateChanged;
    }

    /// <summary>登录成功后进入聊天页：加载好友与本地记录、上传公钥、建立实时连接。</summary>
    public async Task EnterAsync(Session session)
    {
        _session = session;
        Nickname = session.Nickname;
        UserId = session.UserId;

        Contacts.Clear();
        _conversations.Clear();
        SelectedContact = null;
        Messages = new ObservableCollection<ChatMessageItem>
        {
            ChatMessageItem.System($"{session.Nickname} 已登录。请在左侧添加好友并选择聊天对象。")
        };
        ConnectionStatus = "准备连接…";

        await LoadFriendsAsync(session);
        await LoadHistoryAsync(session);

        // 私钥不出本机，公钥要先交给服务端，别人才能给你加密。
        var keyError = await _api.PublishPublicKeyAsync(session.BaseUrl, session.UserId, session.Token, _crypto.PublicKey);
        if (keyError is not null)
        {
            FriendStatus = $"公钥上传失败：{keyError}；别人暂时无法给你发加密消息。";
        }

        ConnectionStatus = "正在连接实时服务…";
        await _connection.ConnectAsync(session);
    }

    [RelayCommand]
    private async Task AddFriendAsync()
    {
        if (_session is null)
        {
            FriendStatus = "请先登录。";
            return;
        }

        var friendId = FriendLookupId.Trim();
        if (string.IsNullOrWhiteSpace(friendId))
        {
            FriendStatus = "请输入好友唯一 ID。";
            return;
        }

        if (friendId == UserId)
        {
            FriendStatus = "不能添加自己。";
            return;
        }

        if (Contacts.Any(contact => contact.UserId == friendId))
        {
            FriendStatus = "这个好友已经在列表里。";
            return;
        }

        var result = await _api.AddFriendAsync(_session.BaseUrl, _session.UserId, _session.Token, friendId);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = $"添加失败：{result.Error}";
            return;
        }

        var contact = ContactItem.FromProfile(result.Value);
        Contacts.Add(contact);
        SelectedContact = contact;
        GetConversation(contact.UserId).Add(ChatMessageItem.System($"已添加好友 {contact.Name}，可以开始聊天。"));
        FriendLookupId = string.Empty;
        FriendStatus = $"已添加好友：{contact.Name}";
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var text = OutgoingMessage.Trim();
        if (_session is null || SelectedContact is null || text.Length == 0)
        {
            return;
        }

        if (text.Length > MaxMessageLength)
        {
            Messages.Add(ChatMessageItem.System($"单条消息最多 {MaxMessageLength} 字，这条有 {text.Length} 字。"));
            return;
        }

        if (!await EnsureRecipientKeyAsync(SelectedContact))
        {
            return;
        }

        var contactUserId = SelectedContact.UserId;
        var error = await _connection.SendPrivateMessageAsync(_session, contactUserId, text, SelectedContact.PublicKey!);
        if (error is not null)
        {
            Messages.Add(ChatMessageItem.System($"发送失败：{error}"));
            return;
        }

        GetConversation(contactUserId).Add(ChatMessageItem.Mine(Nickname, text));
        OutgoingMessage = string.Empty;
        PersistInBackground(contactUserId);
    }

    private bool CanSend()
        => _session is not null
           && _connection.IsConnected
           && SelectedContact is not null
           && !string.IsNullOrWhiteSpace(OutgoingMessage);

    partial void OnSelectedContactChanged(ContactItem? value)
    {
        if (value is null)
        {
            ChatTitle = "未选择联系人";
            ChatSubtitle = "从左侧选择好友开始聊天";
            Messages = new ObservableCollection<ChatMessageItem>
            {
                ChatMessageItem.System("请选择左侧好友开始聊天。")
            };
            return;
        }

        ChatTitle = value.Name;
        ChatSubtitle = value.UserId;
        Messages = GetConversation(value.UserId);
    }

    private async Task LoadFriendsAsync(Session session)
    {
        FriendStatus = "正在加载好友列表…";
        var result = await _api.GetFriendsAsync(session.BaseUrl, session.UserId, session.Token);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = $"好友列表加载失败：{result.Error}";
            return;
        }

        foreach (var profile in result.Value)
        {
            Contacts.Add(ContactItem.FromProfile(profile));
        }

        FriendStatus = result.Value.Count == 0
            ? "还没有好友，用唯一 ID 添加一个吧。"
            : $"已加载 {result.Value.Count} 个好友。";
    }

    private async Task LoadHistoryAsync(Session session)
    {
        if (!_history.IsUnlocked)
        {
            return;
        }

        var saved = await _history.LoadAsync();
        foreach (var (contactUserId, items) in saved)
        {
            var conversation = GetConversation(contactUserId);
            foreach (var item in items)
            {
                conversation.Add(item);
            }
        }

        // 有历史但好友关系里没有的（比如对方把自己删了），补进联系人，别让记录读不出来。
        foreach (var contactUserId in saved.Keys)
        {
            if (Contacts.Any(contact => contact.UserId == contactUserId))
            {
                continue;
            }

            var profile = await _api.GetProfileAsync(session.BaseUrl, contactUserId);
            if (profile.IsSuccess && profile.Value is not null)
            {
                Contacts.Add(ContactItem.FromProfile(profile.Value));
            }
        }
    }

    /// <summary>确保拿到对方公钥：加好友时已经带回来，陌生人来消息的情况需要补查一次。</summary>
    private async Task<bool> EnsureRecipientKeyAsync(ContactItem contact)
    {
        if (!string.IsNullOrWhiteSpace(contact.PublicKey))
        {
            return true;
        }

        if (_session is null)
        {
            return false;
        }

        var result = await _api.GetProfileAsync(_session.BaseUrl, contact.UserId);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = $"拿不到对方公钥：{result.Error}";
            return false;
        }

        if (string.IsNullOrWhiteSpace(result.Value.PublicKey))
        {
            FriendStatus = "对方还没上传公钥，等他登录一次后你才能加密发送。";
            return false;
        }

        contact.PublicKey = result.Value.PublicKey;
        return true;
    }

    private void OnConnectionStateChanged(string status)
    {
        ConnectionStatus = status;
        SendCommand.NotifyCanExecuteChanged();
    }

    private void OnMessageReceived(IncomingChatMessage message)
    {
        // 自己发出去的消息在 SendAsync 里已经本地回显过，这里只处理对方发来的。
        var partnerId = message.FromUserId == UserId ? message.ToUserId : message.FromUserId;
        if (partnerId == UserId)
        {
            return;
        }

        var contact = Contacts.FirstOrDefault(item => item.UserId == partnerId);
        if (contact is null)
        {
            contact = new ContactItem(partnerId, message.FromNickname);
            Contacts.Add(contact);
            FriendStatus = $"收到来自 {message.FromNickname} 的消息，已加入联系人。";
        }

        GetConversation(partnerId).Add(ChatMessageItem.Other(message.FromNickname, message.Content));
        PersistInBackground(partnerId);
    }

    /// <summary>把某个会话的本地加密记录写盘。失败只影响“下次能不能恢复”，不该打扰用户。</summary>
    private void PersistInBackground(string contactUserId)
    {
        if (!_history.IsUnlocked)
        {
            return;
        }

        _ = SaveAsync(contactUserId);

        async Task SaveAsync(string userId)
        {
            try
            {
                await _history.SaveAsync(userId, GetConversation(userId));
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
            {
                // 磁盘/权限问题：静默降级，下次消息再试。
            }
        }
    }

    private ObservableCollection<ChatMessageItem> GetConversation(string contactUserId)
    {
        if (!_conversations.TryGetValue(contactUserId, out var conversation))
        {
            conversation = new ObservableCollection<ChatMessageItem>();
            _conversations[contactUserId] = conversation;
        }

        return conversation;
    }
}
