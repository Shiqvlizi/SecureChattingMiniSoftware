using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureChattingMiniSoftware.Models;
using SecureChattingMiniSoftware.Services;

namespace SecureChattingMiniSoftware.ViewModels;

/// <summary>
/// 聊天页 ViewModel：联系人（从服务端好友关系加载）、会话切换、加好友、发消息。
/// 消息容器与本地加密落盘在 <see cref="ConversationStore"/>，网络在 ServerApi / ChatConnection，
/// 加密在 CryptoService —— 这里只做界面状态与命令编排。
/// </summary>
public partial class ChatViewModel : ObservableObject
{
    /// <summary>单条消息明文上限，和服务端 ChatLimits 的密文上限对应（4000 字 → Base64 密文约 5.4K）。</summary>
    private const int MaxMessageLength = 4000;

    private readonly ServerApi _api;
    private readonly ChatConnection _connection;
    private readonly CryptoService _crypto;
    private readonly ConversationStore _conversations;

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

    /// <summary>收到但还没处理的好友申请。</summary>
    [ObservableProperty]
    private ObservableCollection<FriendRequestItem> _friendRequests = new();

    [ObservableProperty]
    private bool _hasFriendRequests;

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

    /// <summary>当前会话里有没有发送失败的消息（决定“重发失败”按钮是否出现）。</summary>
    [ObservableProperty]
    private bool _hasFailedMessages;

    public bool HasSelectedContact => SelectedContact is not null;

    public ChatViewModel(
        ServerApi api,
        ChatConnection connection,
        CryptoService crypto,
        ConversationStore conversations)
    {
        _api = api;
        _connection = connection;
        _crypto = crypto;
        _conversations = conversations;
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
        FriendRequests.Clear();
        HasFriendRequests = false;
        _conversations.Reset();
        SelectedContact = null;
        Messages = new ObservableCollection<ChatMessageItem>
        {
            ChatMessageItem.System($"{session.Nickname} 已登录。请在左侧添加好友并选择聊天对象。")
        };
        ConnectionStatus = "准备连接…";

        await LoadFriendsAsync(session);
        await LoadFriendRequestsAsync(session);
        await RestoreHistoryAsync(session);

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

        // 和旧十六进制 ID 保持同样的容错：去空格、转小写
        var friendId = FriendLookupId.Trim().ToLowerInvariant();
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

        var result = await _api.SendFriendRequestAsync(_session.BaseUrl, _session.UserId, _session.Token, friendId);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = $"发送申请失败：{result.Error}";
            return;
        }

        FriendLookupId = string.Empty;

        // 对方此前也申请过你：服务端直接建立了双向关系
        if (result.Value.Status == "accepted" && result.Value.Friend is not null)
        {
            var accepted = ContactItem.FromProfile(result.Value.Friend);
            if (Contacts.All(existing => existing.UserId != accepted.UserId))
            {
                Contacts.Add(accepted);
            }

            SelectedContact = accepted;
            FriendStatus = $"对方之前也申请过你，已直接成为好友：{accepted.Name}";
            return;
        }

        FriendStatus = $"好友申请已发送给 {result.Value.Friend?.Nickname ?? friendId}，等对方同意。";
    }

    /// <summary>同意一条好友申请：服务端建立双向关系，客户端补进联系人。</summary>
    [RelayCommand]
    private async Task AcceptRequestAsync(FriendRequestItem? request)
    {
        if (_session is null || request is null)
        {
            return;
        }

        var result = await _api.AcceptFriendRequestAsync(_session.BaseUrl, _session.UserId, _session.Token, request.UserId);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = $"同意失败：{result.Error}";
            return;
        }

        RemoveRequest(request);
        var contact = ContactItem.FromProfile(result.Value);
        if (Contacts.All(existing => existing.UserId != contact.UserId))
        {
            Contacts.Add(contact);
        }

        SelectedContact = contact;
        FriendStatus = $"已添加好友：{contact.Name}";
    }

    /// <summary>拒绝一条好友申请：只清掉申请，不建立任何关系。</summary>
    [RelayCommand]
    private async Task RejectRequestAsync(FriendRequestItem? request)
    {
        if (_session is null || request is null)
        {
            return;
        }

        var error = await _api.RejectFriendRequestAsync(_session.BaseUrl, _session.UserId, _session.Token, request.UserId);
        if (error is not null)
        {
            FriendStatus = $"拒绝失败：{error}";
            return;
        }

        RemoveRequest(request);
        FriendStatus = $"已拒绝 {request.Name} 的好友申请。";
    }

    [RelayCommand]
    private async Task RefreshRequestsAsync()
    {
        if (_session is not null)
        {
            await LoadFriendRequestsAsync(_session);
        }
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

        var contact = SelectedContact;
        OutgoingMessage = string.Empty;

        // 先本地回显（状态=发送中），再按真实结果改写状态；失败的消息留在原位置可以重发。
        var message = ChatMessageItem.Mine(Nickname, text);
        _conversations.Append(contact.UserId, message);
        await DeliverAsync(contact, message);
    }

    /// <summary>把一条自己发的消息交给实时连接，并按结果更新投递状态（保留在原来的位置）。</summary>
    private async Task DeliverAsync(ContactItem contact, ChatMessageItem message)
    {
        if (_session is null)
        {
            return;
        }

        if (!await EnsureRecipientKeyAsync(contact))
        {
            _conversations.Replace(contact.UserId, message, message with
            {
                Delivery = MessageDeliveryState.Failed,
                Failure = "拿不到对方公钥"
            });
            RefreshFailedState();
            return;
        }

        var error = await _connection.SendPrivateMessageAsync(_session, contact.UserId, message.Content, contact.PublicKey!);
        var updated = error is null
            ? message with { Delivery = MessageDeliveryState.Sent }
            : message with { Delivery = MessageDeliveryState.Failed, Failure = error };

        _conversations.Replace(contact.UserId, message, updated);
        RefreshFailedState();
    }

    /// <summary>按顺序重发当前会话里所有失败的消息。</summary>
    [RelayCommand]
    private async Task RetryFailedAsync()
    {
        if (_session is null || SelectedContact is null)
        {
            return;
        }

        var contact = SelectedContact;
        var failed = _conversations.Get(contact.UserId).Where(message => message.IsFailed).ToArray();
        foreach (var message in failed)
        {
            var pending = message with { Delivery = MessageDeliveryState.Sending, Failure = null };
            _conversations.Replace(contact.UserId, message, pending);
            await DeliverAsync(contact, pending);
        }
    }

    /// <summary>删除好友：服务端删关系，客户端移出列表并清掉内存中的会话（本地加密文件保留）。</summary>
    [RelayCommand]
    private async Task RemoveFriendAsync()
    {
        if (_session is null || SelectedContact is null)
        {
            return;
        }

        var contact = SelectedContact;
        var error = await _api.RemoveFriendAsync(_session.BaseUrl, _session.UserId, _session.Token, contact.UserId);
        if (error is not null)
        {
            FriendStatus = $"删除好友失败：{error}";
            return;
        }

        Contacts.Remove(contact);
        _conversations.Remove(contact.UserId);
        SelectedContact = null;
        FriendStatus = $"已删除好友：{contact.Name}（本地聊天记录仍保留）";
    }

    private void RefreshFailedState()
    {
        HasFailedMessages = SelectedContact is not null
            && _conversations.Get(SelectedContact.UserId).Any(message => message.IsFailed);
    }

    private bool CanSend()
        => _session is not null
           && _connection.IsConnected
           && SelectedContact is not null
           && !string.IsNullOrWhiteSpace(OutgoingMessage);

    partial void OnSelectedContactChanged(ContactItem? value)
    {
        OnPropertyChanged(nameof(HasSelectedContact));

        if (value is null)
        {
            ChatTitle = "未选择联系人";
            ChatSubtitle = "从左侧选择好友开始聊天";
            Messages = new ObservableCollection<ChatMessageItem>
            {
                ChatMessageItem.System("请选择左侧好友开始聊天。")
            };
            HasFailedMessages = false;
            return;
        }

        ChatTitle = value.Name;
        ChatSubtitle = value.UserId;
        Messages = _conversations.Get(value.UserId);
        RefreshFailedState();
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

    private async Task LoadFriendRequestsAsync(Session session)
    {
        var result = await _api.GetFriendRequestsAsync(session.BaseUrl, session.UserId, session.Token);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = $"好友申请加载失败：{result.Error}";
            return;
        }

        FriendRequests.Clear();
        foreach (var request in result.Value)
        {
            FriendRequests.Add(FriendRequestItem.FromIncoming(request));
        }

        RefreshRequestState();
    }

    private void RemoveRequest(FriendRequestItem request)
    {
        FriendRequests.Remove(request);
        RefreshRequestState();
    }

    private void RefreshRequestState() => HasFriendRequests = FriendRequests.Count > 0;

    private async Task RestoreHistoryAsync(Session session)
    {
        var restoredContactIds = await _conversations.RestoreAsync();
        if (restoredContactIds.Count == 0)
        {
            return;
        }

        // 有历史但好友关系里没有的（比如对方把自己删了），补进联系人，别让记录读不出来。
        foreach (var contactUserId in restoredContactIds)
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

        if (Contacts.FirstOrDefault(item => item.UserId == partnerId) is null)
        {
            Contacts.Add(new ContactItem(partnerId, message.FromNickname));
            FriendStatus = $"收到来自 {message.FromNickname} 的消息，已加入联系人。";
        }

        _conversations.Append(partnerId, ChatMessageItem.Other(message.FromNickname, message.Content));
    }
}
