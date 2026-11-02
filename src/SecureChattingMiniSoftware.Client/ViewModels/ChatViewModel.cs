using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureChattingMiniSoftware.Models;
using SecureChattingMiniSoftware.Services;

namespace SecureChattingMiniSoftware.ViewModels;

/// <summary>
/// 聊天页 ViewModel：联系人、会话切换、加好友、发消息。
/// 网络细节全部在 ServerApi / ChatConnection 里，这里只做界面状态编排。
/// </summary>
public partial class ChatViewModel : ObservableObject
{
    private readonly ServerApi _api;
    private readonly ChatConnection _connection;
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

    public ChatViewModel(ServerApi api, ChatConnection connection)
    {
        _api = api;
        _connection = connection;
        _connection.MessageReceived += OnMessageReceived;
        _connection.StateChanged += OnConnectionStateChanged;
    }

    /// <summary>登录成功后进入聊天页：初始化会话、清空历史、建立实时连接。</summary>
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
        FriendStatus = "可以通过好友唯一 ID 添加联系人。";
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

        var result = await _api.GetProfileAsync(_session.ServerHost, _session.ServerPort, friendId);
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

        var error = await _connection.SendPrivateMessageAsync(_session, SelectedContact.UserId, text);
        if (error is not null)
        {
            Messages.Add(ChatMessageItem.System($"发送失败：{error}"));
            return;
        }

        GetConversation(SelectedContact.UserId).Add(ChatMessageItem.Mine(Nickname, text));
        OutgoingMessage = string.Empty;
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
