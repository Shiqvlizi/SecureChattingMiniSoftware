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

    /// <summary>删除好友后联系人仍留在列表里，第二行显示这句（发消息会被服务端拒绝）。</summary>
    private const string NotFriendStatus = "已不是好友，发消息会被拒绝";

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

    /// <summary>删除好友前先问一句，防误点。</summary>
    [ObservableProperty]
    private bool _isConfirmingDelete;

    public bool HasSelectedContact => SelectedContact is not null;

    public ChatViewModel(
        ServerApi api,
        ChatConnection connection,
        CryptoService crypto,
        ConversationStore conversations,
        FriendRequestsViewModel requests)
    {
        _api = api;
        _connection = connection;
        _crypto = crypto;
        _conversations = conversations;
        Requests = requests;
        Requests.StatusReported += status => FriendStatus = status;
        Requests.FriendAccepted += OnFriendAccepted;
        _connection.MessageReceived += OnMessageReceived;
        _connection.StateChanged += OnConnectionStateChanged;
        _connection.SocialChanged += OnSocialChanged;
        _connection.FriendRequestRejected += OnFriendRequestRejected;
    }

    /// <summary>侧栏的好友申请区块。它只负责申请本身，联系人仍由这里管。</summary>
    public FriendRequestsViewModel Requests { get; }

    /// <summary>退出登录后通知壳：拿着这个用户 ID 清本地密钥并切回认证页。</summary>
    public event Action<string>? LoggedOut;

    /// <summary>退出登录：断连接、清界面状态，再由壳去清本机密钥。</summary>
    [RelayCommand]
    private async Task LogoutAsync()
    {
        var lastUserId = UserId;
        await LeaveAsync();
        LoggedOut?.Invoke(lastUserId);
    }

    /// <summary>离开聊天页：断开实时连接并清掉内存里的会话与列表（本地加密文件不动）。</summary>
    public async Task LeaveAsync()
    {
        await _connection.DisconnectAsync();

        _session = null;
        Contacts.Clear();
        Requests.Reset();
        _conversations.Reset();
        SelectedContact = null;
        Messages = new ObservableCollection<ChatMessageItem>();
        OutgoingMessage = string.Empty;
        HasFailedMessages = false;
        IsConfirmingDelete = false;
        Nickname = string.Empty;
        UserId = string.Empty;
        ChatTitle = "未选择联系人";
        ChatSubtitle = "从左侧选择好友开始聊天";
        ConnectionStatus = "已退出登录。";
        FriendStatus = "登录后可以按好友唯一 ID 添加联系人。";
    }

    /// <summary>登录成功后进入聊天页：加载好友与本地记录、上传公钥、建立实时连接。</summary>
    public async Task EnterAsync(Session session)
    {
        _session = session;
        Nickname = session.Nickname;
        UserId = session.UserId;

        Contacts.Clear();
        Requests.Reset();
        _conversations.Reset();
        SelectedContact = null;
        Messages = new ObservableCollection<ChatMessageItem>
        {
            ChatMessageItem.System($"{session.Nickname} 已登录。请在左侧添加好友并选择聊天对象。")
        };
        ConnectionStatus = "准备连接…";

        // 先恢复本地历史里的联系人，再拉服务端好友列表：这样好友列表能顺带把
        // “已不是好友”的状态标回历史联系人身上（重启后状态不会丢）。
        await RestoreHistoryAsync(session);
        await LoadFriendsAsync(session);
        await Requests.LoadAsync(session);

        // 私钥不出本机，公钥要先交给服务端，别人才能给你加密（也能给你发离线消息）。
        var publicKey = _crypto.PublicKey;
        if (publicKey is null)
        {
            FriendStatus = "本机身份未解锁，公钥没上传：别人暂时无法给你发加密消息。";
        }
        else
        {
            var keyError = await _api.PublishPublicKeyAsync(session.BaseUrl, session.UserId, session.Token, publicKey);
            if (keyError is not null)
            {
                FriendStatus = $"公钥上传失败：{keyError}；别人暂时无法给你发加密消息。";
            }
        }

        ConnectionStatus = "正在连接实时服务…";
        await _connection.ConnectAsync(session);
    }

    /// <summary>按 ID 搜索到的账号；没搜到就是 null（界面据此显示“没有这个账号”）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCandidate))]
    private FriendCandidate? _foundCandidate;

    public bool HasCandidate => FoundCandidate is not null;

    /// <summary>第一步：按唯一 ID 搜索，先让人看到搜到的是谁，再决定要不要加。</summary>
    [RelayCommand]
    private async Task SearchFriendAsync()
    {
        if (_session is null)
        {
            FriendStatus = "请先登录。";
            FoundCandidate = null;
            return;
        }

        // 和旧十六进制 ID 保持同样的容错：去空格、转小写
        var friendId = FriendLookupId.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(friendId))
        {
            FriendStatus = "请输入对方唯一 ID。";
            FoundCandidate = null;
            return;
        }

        if (friendId == UserId)
        {
            FriendStatus = "不能添加自己。";
            FoundCandidate = null;
            return;
        }

        // 只有“确实是好友”才拦；删掉后仍留在列表里的那一栏允许重新搜索添加
        if (Contacts.Any(contact => contact.UserId == friendId && contact.IsFriend))
        {
            FriendStatus = "这个好友已经在列表里。";
            FoundCandidate = null;
            return;
        }

        FoundCandidate = null;
        FriendStatus = "正在搜索…";

        var result = await _api.GetProfileAsync(_session.BaseUrl, friendId);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = result.StatusCode == 404
                ? $"没有找到 ID 为 {friendId} 的账号。"
                : $"搜索失败：{result.Error}";
            return;
        }

        FoundCandidate = new FriendCandidate(result.Value.UserId, result.Value.Nickname);
        FriendStatus = $"找到 {FoundCandidate.Name}，点「添加」发送好友申请。";
    }

    /// <summary>第二步：对搜索结果发送好友申请。</summary>
    [RelayCommand]
    private async Task AddFriendAsync()
    {
        if (_session is null || FoundCandidate is null)
        {
            return;
        }

        var candidate = FoundCandidate;
        var result = await _api.SendFriendRequestAsync(_session.BaseUrl, _session.UserId, _session.Token, candidate.UserId);
        if (!result.IsSuccess || result.Value is null)
        {
            FriendStatus = $"发送申请失败：{result.Error}";
            return;
        }

        FoundCandidate = null;
        FriendLookupId = string.Empty;

        // 对方此前也申请过你：服务端直接建立了双向关系
        if (result.Value.Status == "accepted" && result.Value.Friend is not null)
        {
            OnFriendAccepted(result.Value.Friend);
            FriendStatus = $"对方之前也申请过你，已直接成为好友：{result.Value.Friend.Nickname}";
            return;
        }

        FriendStatus = $"好友申请已发送给 {candidate.Name}，等对方同意。";
    }

    /// <summary>手动刷新好友和申请。对方同意你的申请后，靠这个把新好友拉进来（目前没有推送）。</summary>
    [RelayCommand]
    private async Task RefreshFriendsAsync()
    {
        if (_session is null)
        {
            return;
        }

        await LoadFriendsAsync(_session);
        await Requests.LoadAsync(_session);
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

    /// <summary>复制唯一 ID 后给一句反馈（剪贴板写入本身在 View 里做，VM 只负责说结果）。</summary>
    public void NotifyUserIdCopied()
    {
        if (!string.IsNullOrWhiteSpace(UserId))
        {
            FriendStatus = $"已复制你的唯一 ID：{UserId}";
        }
    }

    /// <summary>点“删除好友”先进入二次确认。</summary>
    [RelayCommand]
    private void AskDeleteFriend() => IsConfirmingDelete = SelectedContact is not null;

    [RelayCommand]
    private void CancelDeleteFriend() => IsConfirmingDelete = false;

    /// <summary>删除好友：服务端双向删除，客户端移出列表并清掉内存中的会话（本地加密文件保留）。</summary>
    [RelayCommand]
    private async Task DeleteFriendAsync()
    {
        IsConfirmingDelete = false;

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

        // 删除好友后不再移除这一栏：像 QQ/微信那样留着，只是状态变成“已不是好友”，
        // 发消息会被服务端拒绝（气泡上出现红色感叹号），重新加回好友后自动恢复。
        contact.IsFriend = false;
        contact.Status = NotFriendStatus;
        _conversations.Append(contact.UserId, ChatMessageItem.System($"你已把 {contact.Name} 从好友中删除，双方都不再是好友。"));
        FriendStatus = $"已删除好友：{contact.Name}（重新搜索并加回后即可正常聊天）";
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

        // 打开会话即视为已读
        value.UnreadCount = 0;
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

        var serverFriendIds = result.Value.Select(profile => profile.UserId).ToHashSet(StringComparer.Ordinal);

        // 好友关系变了（对方删了我 / 恢复了）：联系人仍留在列表里，只切状态；
        // 掉成非好友时补一条系统提示，让人知道从哪开始发不出消息了。
        foreach (var contact in Contacts)
        {
            var isFriend = serverFriendIds.Contains(contact.UserId);
            var wasFriend = contact.IsFriend;

            contact.IsFriend = isFriend;
            contact.Status = isFriend ? "点击开始聊天" : NotFriendStatus;

            if (wasFriend && !isFriend)
            {
                _conversations.Append(contact.UserId, ChatMessageItem.System($"你和 {contact.Name} 已不是好友。"));
            }
        }

        // 幂等添加：已经在列表里的不要再加一遍（会丢未读数）
        foreach (var profile in result.Value)
        {
            if (Contacts.Any(existing => existing.UserId == profile.UserId))
            {
                continue;
            }

            var contact = ContactItem.FromProfile(profile);
            contact.IsFriend = true;
            Contacts.Add(contact);
        }

        if (FriendStatus.StartsWith("正在加载", StringComparison.Ordinal))
        {
            FriendStatus = result.Value.Count > 0
                ? $"已加载 {result.Value.Count} 个好友。"
                : Contacts.Count > 0
                    ? "目前没有好友（列表里保留的是已解除关系的联系人）。"
                    : "还没有好友，用唯一 ID 添加一个吧。";
        }
    }

    /// <summary>好友申请被同意：把对方标回好友并选中，开始聊天（也用于删除后又加回来的情况）。</summary>
    private void OnFriendAccepted(UserProfileResponse profile)
    {
        var contact = Contacts.FirstOrDefault(item => item.UserId == profile.UserId);
        if (contact is null)
        {
            contact = ContactItem.FromProfile(profile);
            Contacts.Add(contact);
        }

        contact.IsFriend = true;
        contact.Status = "点击开始聊天";
        contact.PublicKey ??= profile.PublicKey;
        SelectedContact = contact;
    }

    /// <summary>对方拒绝了申请：申请人这边没有任何“列表变化”，所以单独给一句提示。</summary>
    private void OnFriendRequestRejected(FriendRequestRejected rejected)
        => FriendStatus = $"{rejected.ByNickname} 拒绝了你的好友申请。";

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

        var contact = Contacts.FirstOrDefault(item => item.UserId == partnerId);
        if (contact is null)
        {
            contact = new ContactItem(partnerId, message.FromNickname);
            Contacts.Add(contact);
            FriendStatus = $"收到来自 {message.FromNickname} 的消息，已加入联系人。";
        }

        _conversations.Append(partnerId, ChatMessageItem.Other(message.FromNickname, message.Content));

        // 正在看这个会话就不算未读
        if (SelectedContact?.UserId != partnerId)
        {
            contact.UnreadCount++;
        }
    }

    /// <summary>服务端推来的“好友/申请变了”：重拉好友与申请，不需要用户手动刷新。</summary>
    private void OnSocialChanged()
    {
        if (_session is null)
        {
            return;
        }

        _ = RefreshSocialAsync(_session);
    }

    private async Task RefreshSocialAsync(Session session)
    {
        try
        {
            await LoadFriendsAsync(session);
            await Requests.LoadAsync(session);
        }
        catch (Exception)
        {
            // 刷新失败不该影响正在进行的会话，下次通知或手动刷新再补。
        }
    }
}
