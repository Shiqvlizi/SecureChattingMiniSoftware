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
        hub.Reconnecting += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接正在重连…"));
            return Task.CompletedTask;
        };
        hub.Reconnected += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接已恢复（端到端加密）"));
            return Task.CompletedTask;
        };
        hub.Closed += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接已断开"));
            return Task.CompletedTask;
        };

        _hub = hub;
        await hub.StartAsync().ConfigureAwait(false);
        Post(() => StateChanged?.Invoke("实时聊天已连接 · 消息端到端加密"));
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
            return ex.Message;
        }
    }

    public async ValueTask DisposeAsync() => await DisposeHubAsync().ConfigureAwait(false);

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
                "（这条消息无法解密：对方可能用的是你上一轮登录时的公钥）",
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
