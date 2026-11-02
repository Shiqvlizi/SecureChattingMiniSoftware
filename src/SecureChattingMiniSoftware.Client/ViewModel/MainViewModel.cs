using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.AspNetCore.SignalR.Client;
using SecureChattingMiniSoftware.Networking;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace SecureChattingMiniSoftware.ViewModel
{
    public partial class MainViewModel : ObservableObject
    {
        private const int LocalLoopbackPort = 5001;
        private readonly string _clientId = Guid.NewGuid().ToString("N");
        private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<string, ObservableCollection<ChatMessageItem>> _conversations = new();

        private TcpChatListener? _listener;
        private TcpClient? _senderClient;
        private StreamWriter? _writer;
        private HubConnection? _hubConnection;

        [ObservableProperty]
        private string _nickname = $"用户{Random.Shared.Next(1000, 9999)}";

        [ObservableProperty]
        private string _serverHost = "127.0.0.1";

        [ObservableProperty]
        private int _serverPort = 5080;

        [ObservableProperty]
        private string _userPassword = string.Empty;

        [ObservableProperty]
        private string _userId = string.Empty;

        [ObservableProperty]
        private string _sessionToken = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendCommand))]
        private bool _isAuthenticated;

        [ObservableProperty]
        private AuthMode _authMode = AuthMode.Login;

        public bool IsLoginMode => AuthMode == AuthMode.Login;

        public bool IsRegisterMode => AuthMode == AuthMode.Register;

        [ObservableProperty]
        private string _authStatus = "未注册/未登录";

        [ObservableProperty]
        private string _connectionStatus = "未连接";

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendCommand))]
        private string _outgoingMessage = string.Empty;

        [ObservableProperty]
        private ObservableCollection<ContactItem> _contacts = new();

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendCommand))]
        private ContactItem? _selectedContact;

        [ObservableProperty]
        private ObservableCollection<ChatMessageItem> _chatMessages = new()
        {
            ChatMessageItem.System("请先登录，然后在左侧添加好友并选择聊天对象。")
        };

        [ObservableProperty]
        private string _friendLookupId = string.Empty;

        [ObservableProperty]
        private string _friendStatus = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendCommand))]
        private bool _isConnected;

        public MainViewModel()
        {
            AuthStatus = "请选择登录或注册。";
        }

        partial void OnAuthModeChanged(AuthMode value)
        {
            OnPropertyChanged(nameof(IsLoginMode));
            OnPropertyChanged(nameof(IsRegisterMode));
            AuthStatus = value == AuthMode.Login ? "请输入唯一 ID 和密码登录。" : "请输入昵称和密码注册。";
        }

        partial void OnSelectedContactChanged(ContactItem? value)
        {
            if (value is null)
            {
                ChatMessages = new ObservableCollection<ChatMessageItem>
                {
                    ChatMessageItem.System("请选择左侧好友开始聊天。")
                };
                return;
            }

            ChatMessages = GetConversation(value.UserId);
        }

        [RelayCommand]
        private void ShowLogin()
        {
            AuthMode = AuthMode.Login;
        }

        [RelayCommand]
        private void ShowRegister()
        {
            AuthMode = AuthMode.Register;
        }

        [RelayCommand]
        private async Task Register()
        {
            if (!ValidateServerAccountInput(requireUserId: false)) return;

            try
            {
                using var client = CreateHttpClient();
                var response = await client.PostAsJsonAsync("/api/users/register", new RegisterUserRequest(Nickname.Trim(), UserPassword));

                if (!response.IsSuccessStatusCode)
                {
                    AuthStatus = $"注册失败：{response.StatusCode}";
                    return;
                }

                var result = await response.Content.ReadFromJsonAsync<RegisterUserResponse>(_jsonOptions);
                UserId = result?.UserId ?? string.Empty;
                AuthMode = AuthMode.Login;
                AuthStatus = $"注册成功，唯一 ID：{UserId}。请保存它并登录。";
            }
            catch (Exception ex)
            {
                AuthStatus = $"注册失败：{ex.Message}";
            }
        }

        [RelayCommand]
        private async Task Login()
        {
            if (!ValidateServerAccountInput(requireUserId: true)) return;

            try
            {
                using var client = CreateHttpClient();
                var response = await client.PostAsJsonAsync("/api/users/login", new LoginUserRequest(UserId.Trim(), UserPassword));

                if (!response.IsSuccessStatusCode)
                {
                    AuthStatus = $"登录失败：{response.StatusCode}";
                    return;
                }

                var result = await response.Content.ReadFromJsonAsync<LoginUserResponse>(_jsonOptions);
                SessionToken = result?.SessionToken ?? string.Empty;
                if (string.IsNullOrWhiteSpace(SessionToken))
                {
                    AuthStatus = "登录失败：服务端未返回会话。";
                    return;
                }

                if (!string.IsNullOrWhiteSpace(result?.Nickname))
                {
                    Nickname = result.Nickname;
                }

                IsAuthenticated = true;
                AuthStatus = $"登录成功：{UserId}";
                FriendStatus = "可以通过好友唯一 ID 添加联系人。";
                SelectedContact = null;
                ChatMessages = new ObservableCollection<ChatMessageItem>
                {
                    ChatMessageItem.System($"{Nickname} 已登录。请选择左侧好友开始聊天。")
                };

                await ConnectRealtimeAsync();
            }
            catch (Exception ex)
            {
                AuthStatus = $"登录失败：{ex.Message}";
            }
        }

        [RelayCommand]
        private async Task AddFriend()
        {
            if (!IsAuthenticated)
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

            if (friendId == UserId.Trim())
            {
                FriendStatus = "不能添加自己。";
                return;
            }

            if (Contacts.Any(contact => contact.UserId == friendId))
            {
                FriendStatus = "这个好友已经在列表里。";
                return;
            }

            try
            {
                using var client = CreateHttpClient();
                var friend = await client.GetFromJsonAsync<UserProfileResponse>($"/api/users/{Uri.EscapeDataString(friendId)}", _jsonOptions);
                if (friend is null)
                {
                    FriendStatus = "未找到该用户。";
                    return;
                }

                var contact = ContactItem.FromUser(friend.UserId, friend.Nickname);
                Contacts.Add(contact);
                SelectedContact = contact;
                GetConversation(contact.UserId).Add(ChatMessageItem.System($"已添加好友 {friend.Nickname}，可以开始聊天。"));
                FriendLookupId = string.Empty;
                FriendStatus = $"已添加好友：{friend.Nickname}";
            }
            catch (HttpRequestException ex)
            {
                FriendStatus = $"添加失败：{ex.Message}";
            }
            catch (Exception ex)
            {
                FriendStatus = $"添加失败：{ex.Message}";
            }
        }

        [RelayCommand]
        private async Task Connect()
        {
            if (string.IsNullOrWhiteSpace(Nickname))
            {
                ConnectionStatus = "请输入昵称";
                IsConnected = false;
                return;
            }

            if (string.IsNullOrWhiteSpace(ServerHost))
            {
                ConnectionStatus = "请输入服务器地址";
                IsConnected = false;
                return;
            }

            if (ServerPort is < 1 or > 65535)
            {
                ConnectionStatus = "端口范围应为 1-65535";
                IsConnected = false;
                return;
            }

            await CleanupAsync();

            try
            {
                var ip = await ResolveLoopbackAddressAsync(ServerHost);

                _listener = new TcpChatListener();
                _listener.MessageReceived += OnMessageReceived;
                await _listener.StartAsync(ip, LocalLoopbackPort);

                _senderClient = new TcpClient(ip.AddressFamily);
                await _senderClient.ConnectAsync(ip, LocalLoopbackPort);

                _writer = new StreamWriter(_senderClient.GetStream(), Encoding.UTF8)
                {
                    AutoFlush = true
                };

                IsConnected = true;
                ConnectionStatus = $"本地回环已启动：{ip}:{LocalLoopbackPort}";
                UpdateServerContact("本地回环服务器在线");
                ChatMessages.Add(ChatMessageItem.System($"{Nickname} 已连接到本地回环 {ip}:{LocalLoopbackPort}"));
            }
            catch (System.Exception ex)
            {
                IsConnected = false;
                ConnectionStatus = $"连接失败：{ex.Message}";
                UpdateServerContact("连接失败");
                await CleanupAsync();
            }
        }

        [RelayCommand(CanExecute = nameof(CanSend))]
        private async Task Send()
        {
            var text = OutgoingMessage?.Trim();
            if (string.IsNullOrWhiteSpace(text) || SelectedContact is null) return;

            if (_hubConnection?.State != HubConnectionState.Connected)
            {
                ChatMessages.Add(ChatMessageItem.System("实时连接未建立，无法发送。请确认服务端正在运行后重新登录。"));
                return;
            }

            await _hubConnection.InvokeAsync("SendPrivateMessage", UserId.Trim(), SessionToken, SelectedContact.UserId, text);
            GetConversation(SelectedContact.UserId).Add(ChatMessageItem.Mine(Nickname.Trim(), text));
            OutgoingMessage = string.Empty;
        }

        private bool CanSend() => IsAuthenticated && SelectedContact is not null && !string.IsNullOrWhiteSpace(OutgoingMessage);

        private HttpClient CreateHttpClient()
        {
            return new HttpClient
            {
                BaseAddress = new Uri($"http://{ServerHost.Trim()}:{ServerPort}"),
                Timeout = TimeSpan.FromSeconds(8)
            };
        }

        private string ServerBaseUrl => $"http://{ServerHost.Trim()}:{ServerPort}";

        private async Task ConnectRealtimeAsync()
        {
            if (_hubConnection is not null)
            {
                await _hubConnection.DisposeAsync();
                _hubConnection = null;
            }

            _hubConnection = new HubConnectionBuilder()
                .WithUrl($"{ServerBaseUrl}/chatHub?userId={Uri.EscapeDataString(UserId.Trim())}&token={Uri.EscapeDataString(SessionToken)}")
                .WithAutomaticReconnect()
                .Build();

            _hubConnection.On<IncomingChatMessage>("ReceiveMessage", OnRealtimeMessageReceived);
            _hubConnection.Reconnecting += error =>
            {
                ConnectionStatus = "实时连接正在重连...";
                SendCommand.NotifyCanExecuteChanged();
                return Task.CompletedTask;
            };
            _hubConnection.Reconnected += connectionId =>
            {
                ConnectionStatus = "实时连接已恢复";
                SendCommand.NotifyCanExecuteChanged();
                return Task.CompletedTask;
            };
            _hubConnection.Closed += error =>
            {
                ConnectionStatus = "实时连接已断开";
                SendCommand.NotifyCanExecuteChanged();
                return Task.CompletedTask;
            };

            await _hubConnection.StartAsync();
            ConnectionStatus = "实时聊天已连接";
            SendCommand.NotifyCanExecuteChanged();
        }

        private void OnRealtimeMessageReceived(IncomingChatMessage message)
        {
            _ = Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var partnerId = message.FromUserId == UserId ? message.ToUserId : message.FromUserId;
                if (partnerId == UserId)
                {
                    return;
                }

                var contact = Contacts.FirstOrDefault(item => item.UserId == partnerId);
                if (contact is null)
                {
                    contact = ContactItem.FromUser(partnerId, message.FromNickname);
                    Contacts.Add(contact);
                    FriendStatus = $"收到来自 {message.FromNickname} 的消息，已自动加入联系人。";
                }

                var conversation = GetConversation(partnerId);
                conversation.Add(ChatMessageItem.Other(message.FromNickname, message.Content));
            });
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

        private bool ValidateServerAccountInput(bool requireUserId)
        {
            if (string.IsNullOrWhiteSpace(ServerHost))
            {
                AuthStatus = "请输入服务器地址。";
                return false;
            }

            if (ServerPort is < 1 or > 65535)
            {
                AuthStatus = "端口范围应为 1-65535。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(UserPassword) || UserPassword.Length < 6)
            {
                AuthStatus = "用户密码至少需要 6 位。";
                return false;
            }

            if (requireUserId && string.IsNullOrWhiteSpace(UserId))
            {
                AuthStatus = "请输入你的唯一 ID。";
                return false;
            }

            if (!requireUserId && string.IsNullOrWhiteSpace(Nickname))
            {
                AuthStatus = "请输入昵称。";
                return false;
            }

            return true;
        }

        private void OnMessageReceived(string message)
        {
            _ = Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (TryParseWireMessage(message, out var wireMessage))
                {
                    if (wireMessage.ClientId == _clientId) return;

                    ChatMessages.Add(ChatMessageItem.Other(wireMessage.Nickname, wireMessage.Content));
                    return;
                }

                ChatMessages.Add(ChatMessageItem.Other("对方", message));
            });
        }

        private static async Task<IPAddress> ResolveLoopbackAddressAsync(string host)
        {
            var addresses = await Dns.GetHostAddressesAsync(host.Trim());
            var ip = addresses.FirstOrDefault(IPAddress.IsLoopback)
                ?? throw new InvalidOperationException("当前阶段仅允许回环地址（127.0.0.1 / ::1 / localhost）");

            return ip;
        }

        private static bool TryParseWireMessage(string message, out ChatWireMessage wireMessage)
        {
            try
            {
                wireMessage = JsonSerializer.Deserialize<ChatWireMessage>(message) ?? ChatWireMessage.Empty;
                return !string.IsNullOrWhiteSpace(wireMessage.Content);
            }
            catch
            {
                wireMessage = ChatWireMessage.Empty;
                return false;
            }
        }

        private void UpdateServerContact(string status)
        {
            if (Contacts.FirstOrDefault() is { } serverContact)
            {
                serverContact.Status = status;
            }
        }

        private async Task CleanupAsync()
        {
            if (_hubConnection is not null)
            {
                await _hubConnection.DisposeAsync();
                _hubConnection = null;
            }

            if (_listener is not null)
            {
                _listener.MessageReceived -= OnMessageReceived;
                await _listener.StopAsync();
                _listener = null;
            }

            _writer?.Dispose();
            _senderClient?.Close();
            _writer = null;
            _senderClient = null;

            IsConnected = false;
        }
    }

    public enum AuthMode
    {
        Login,
        Register
    }

    public partial class ContactItem(string userId, string name, string status, string initial, Brush accentBrush) : ObservableObject
    {
        public string UserId { get; } = userId;

        public string Name { get; } = name;

        public string Initial { get; } = initial;

        public Brush AccentBrush { get; } = accentBrush;

        [ObservableProperty]
        private string _status = status;

        public static ContactItem FromUser(string userId, string nickname)
        {
            var initial = string.IsNullOrWhiteSpace(nickname) ? "?" : nickname.Trim()[0].ToString();
            return new ContactItem(userId, nickname, userId, initial, new SolidColorBrush(Color.FromRgb(18, 183, 245)));
        }
    }

    public sealed record ChatMessageItem(string Sender, string Content, bool IsMine, bool IsSystem, DateTimeOffset Time)
    {
        public string TimeText => Time.ToString("HH:mm");

        public static ChatMessageItem Mine(string sender, string content) => new(sender, content, true, false, DateTimeOffset.Now);

        public static ChatMessageItem Other(string sender, string content) => new(sender, content, false, false, DateTimeOffset.Now);

        public static ChatMessageItem System(string content) => new("系统", content, false, true, DateTimeOffset.Now);
    }

    public sealed record ChatWireMessage(string ClientId, string MessageId, string Nickname, string Content, DateTimeOffset SentAt)
    {
        public static ChatWireMessage Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty, DateTimeOffset.MinValue);
    }

    public sealed record RegisterUserRequest(string Nickname, string Password);

    public sealed record RegisterUserResponse(string UserId, string Nickname);

    public sealed record LoginUserRequest(string UserId, string Password);

    public sealed record LoginUserResponse(string UserId, string SessionToken, string Nickname);

    public sealed record UserProfileResponse(string UserId, string Nickname);

    public sealed record IncomingChatMessage(string FromUserId, string FromNickname, string ToUserId, string Content, DateTimeOffset SentAt);
}
