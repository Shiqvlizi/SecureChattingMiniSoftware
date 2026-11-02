using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SecureChattingMiniSoftware.Networking
{
    public sealed class TcpChatListener : IAsyncDisposable
    {
        private TcpListener? _listener;
        private TcpClient? _client;
        private StreamReader? _reader;
        private CancellationTokenSource? _cts;

        public event Action<string>? MessageReceived;

        public async Task StartAsync(IPAddress ip, int port)
        {
            await StopAsync();

            _cts = new CancellationTokenSource();
            _listener = new TcpListener(ip, port);
            _listener.Start();

            _ = AcceptAndReadAsync(_cts.Token);
        }

        private async Task AcceptAndReadAsync(CancellationToken token)
        {
            try
            {
                _client = await _listener!.AcceptTcpClientAsync(token);
                _reader = new StreamReader(_client.GetStream(), Encoding.UTF8);

                while (!token.IsCancellationRequested)
                {
                    var line = await _reader.ReadLineAsync(token);
                    if (line is null) break;
                    MessageReceived?.Invoke(line);
                }
            }
            catch
            {
                // TODO: 接入正式日志记录，避免在关闭监听时抛出噪声异常。
            }
        }

        public async Task StopAsync()
        {
            _cts?.Cancel();
            _reader?.Dispose();
            _client?.Close();
            _listener?.Stop();
            _cts?.Dispose();

            _reader = null;
            _client = null;
            _listener = null;
            _cts = null;

            await Task.CompletedTask;
        }

        public async ValueTask DisposeAsync() => await StopAsync();
    }
}