using Microsoft.AspNetCore.SignalR.Client;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// SignalR 实时连接。除了连接生命周期，它还负责加密解密的“最后一米”：
/// 发出去的是密文信封，收进来的也是密文信封，ViewModel 只见明文。
/// 另外它把回调统一切回构造时捕获的 UI 线程上下文，ViewModel 不需要碰 Dispatcher。
/// </summary>
public sealed class ChatConnection : IAsyncDisposable
{
    private readonly CryptoService _crypto;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private HubConnection? _hub;

    public ChatConnection(CryptoService crypto) => _crypto = crypto;

    /// <summary>收到并已解密的消息（已在 UI 线程上触发）。</summary>
    public event Action<IncomingChatMessage>? MessageReceived;

    /// <summary>连接状态文案（已在 UI 线程上触发）。</summary>
    public event Action<string>? StateChanged;

    /// <summary>好友 / 好友申请有变化（服务端只发信号，具体内容由调用方自己刷新）。</summary>
    public event Action? SocialChanged;

    /// <summary>我的好友申请被对方拒绝了（已在 UI 线程上触发）。</summary>
    public event Action<FriendRequestRejected>? FriendRequestRejected;

    public bool IsConnected => _hub?.State == HubConnectionState.Connected;

    public async Task ConnectAsync(Session session)
    {
        await DisposeHubAsync().ConfigureAwait(false);

        var hub = new HubConnectionBuilder()
            .WithUrl(
                $"{session.BaseUrl}/chatHub?userId={Uri.EscapeDataString(session.UserId)}",
                options => options.AccessTokenProvider = () => Task.FromResult<string?>(session.Token))
            .WithAutomaticReconnect()
            .Build();

        hub.On<IncomingEncryptedMessage>("ReceiveMessage", message => Post(() => MessageReceived?.Invoke(Decrypt(message))));
        hub.On("SocialChanged", () => Post(() => SocialChanged?.Invoke()));
        hub.On<FriendRequestRejected>("FriendRequestRejected", rejected => Post(() => FriendRequestRejected?.Invoke(rejected)));
        hub.Reconnecting += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接正在重连…"));
            return Task.CompletedTask;
        };
        hub.Reconnected += async _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接已恢复（端到端加密）"));

            // 断线期间别人发来的消息会排到服务端队列里，重连后补取一次
            await FetchPendingAsync(hub).ConfigureAwait(false);
        };
        hub.Closed += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接已断开"));
            return Task.CompletedTask;
        };

        _hub = hub;
        await hub.StartAsync().ConfigureAwait(false);
        Post(() => StateChanged?.Invoke("实时聊天已连接 · 消息端到端加密"));
        await FetchPendingAsync(hub).ConfigureAwait(false);
    }

    /// <summary>取走服务端替我排队的离线消息（取出即删除），按顺序交给订阅方。</summary>
    private async Task FetchPendingAsync(HubConnection hub)
    {
        try
        {
            var pending = await hub.InvokeAsync<IncomingEncryptedMessage[]>("GetPendingMessages").ConfigureAwait(false);
            foreach (var message in pending)
            {
                var decrypted = Decrypt(message);
                Post(() => MessageReceived?.Invoke(decrypted));
            }
        }
        catch (Exception)
        {
            // 拉离线消息失败不该影响实时聊天，登录时再补。
        }
    }

    /// <summary>
    /// 加密并发送一条私聊消息。返回 null 表示成功，否则是给用户看的原因。
    /// </summary>
    public async Task<string?> SendPrivateMessageAsync(
        Session session, string toUserId, string plaintext, string recipientPublicKey)
    {
        if (_hub is null || _hub.State != HubConnectionState.Connected)
        {
            return "实时连接未建立，请确认服务端正在运行后重新登录。";
        }

        EncryptedPayload payload;
        try
        {
            payload = CryptoService.EncryptFor(recipientPublicKey, plaintext);
        }
        catch (Exception ex)
        {
            return $"加密失败：{ex.Message}";
        }

        try
        {
            await _hub.InvokeAsync("SendPrivateMessage", session.UserId, session.Token, toUserId, payload).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            return DescribeFailure(ex);
        }
    }

    /// <summary>
    /// 把统一异常包装成的第一行英文（"An unexpected error occurred invoking ..."）剥掉，
    /// 只留服务端真正想告诉用户的那句话。
    /// </summary>
    private static string DescribeFailure(Exception exception)
    {
        const string marker = "HubException: ";
        var message = exception.Message;
        var index = message.LastIndexOf(marker, StringComparison.Ordinal);
        return index >= 0
            ? message[(index + marker.Length)..].Trim()
            : message;
    }

    public async ValueTask DisposeAsync() => await DisposeHubAsync().ConfigureAwait(false);

    /// <summary>主动断开实时连接（退出登录时用）。</summary>
    public Task DisconnectAsync() => DisposeHubAsync();

    private IncomingChatMessage Decrypt(IncomingEncryptedMessage message)
    {
        try
        {
            return new IncomingChatMessage(
                message.FromUserId,
                message.FromNickname,
                message.ToUserId,
                _crypto.Decrypt(message.Payload),
                message.SentAt);
        }
        catch (Exception)
        {
            // 解密失败要让人看得见，但不能让整个连接挂掉。
            return new IncomingChatMessage(
                message.FromUserId,
                message.FromNickname,
                message.ToUserId,
                "（这条消息无法解密：对方使用的是你上一把公钥，或本机身份文件被重置过）",
                message.SentAt);
        }
    }

    private async Task DisposeHubAsync()
    {
        if (_hub is null)
        {
            return;
        }

        await _hub.DisposeAsync().ConfigureAwait(false);
        _hub = null;
    }

    /// <summary>把回调切回 UI 线程；没有 UI 上下文（例如单测、控制台）时直接执行。</summary>
    private void Post(Action action)
    {
        if (_uiContext is null || SynchronizationContext.Current == _uiContext)
        {
            action();
            return;
        }

        _uiContext.Post(_ => action(), null);
    }
}
