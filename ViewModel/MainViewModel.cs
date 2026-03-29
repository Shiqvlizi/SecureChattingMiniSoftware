using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureChattingMiniSoftware.Networking;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace SecureChattingMiniSoftware.ViewModel
{
    public partial class MainViewModel : ObservableObject
    {
        private const int Port = 5001;

        private TcpChatListener? _listener;
        private TcpClient? _senderClient;
        private StreamWriter? _writer;

        [ObservableProperty]
        private string _ipAddress = string.Empty;

        [ObservableProperty]
        private string _connectionStatus = "未连接";

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendCommand))]
        private string _outgoingMessage = string.Empty;

        [ObservableProperty]
        private ObservableCollection<string> _incomingMessages = new();

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendCommand))]
        private bool _isConnected;

        [RelayCommand]
        private async Task Connect()
        {
            if (string.IsNullOrWhiteSpace(IpAddress))
            {
                ConnectionStatus = "请输入 IP 地址";
                IsConnected = false;
                return;
            }

            if (!IPAddress.TryParse(IpAddress, out var ip))
            {
                ConnectionStatus = "连接失败：IP 格式不正确";
                IsConnected = false;
                return;
            }

            if (!IPAddress.IsLoopback(ip))
            {
                ConnectionStatus = "当前阶段仅允许回环地址（127.0.0.1 / ::1）";
                IsConnected = false;
                return;
            }

            await CleanupAsync();

            try
            {
                _listener = new TcpChatListener();
                _listener.MessageReceived += OnMessageReceived;
                await _listener.StartAsync(ip, Port);

                _senderClient = new TcpClient(ip.AddressFamily);
                await _senderClient.ConnectAsync(ip, Port);

                _writer = new StreamWriter(_senderClient.GetStream(), Encoding.UTF8)
                {
                    AutoFlush = true
                };

                IsConnected = true;
                ConnectionStatus = $"连接成功：{ip}:{Port}";
                IncomingMessages.Add("系统：监听已启动");
            }
            catch (System.Exception ex)
            {
                IsConnected = false;
                ConnectionStatus = $"连接失败：{ex.Message}";
                await CleanupAsync();
            }
        }

        [RelayCommand(CanExecute = nameof(CanSend))]
        private async Task Send()
        {
            var text = OutgoingMessage?.Trim();
            if (string.IsNullOrWhiteSpace(text) || _writer is null) return;

            await _writer.WriteLineAsync(text);
            IncomingMessages.Add($"我：{text}");
            OutgoingMessage = string.Empty;
        }

        private bool CanSend() => IsConnected && !string.IsNullOrWhiteSpace(OutgoingMessage);

        private void OnMessageReceived(string message)
        {
            _ = Application.Current.Dispatcher.InvokeAsync(() =>
            {
                IncomingMessages.Add($"对方：{message}");
            });
        }

        private async Task CleanupAsync()
        {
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
}
