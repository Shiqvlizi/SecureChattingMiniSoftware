using Microsoft.AspNetCore.SignalR.Client;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// SignalR 实时连接。负责连接生命周期与线程切换：
/// 事件统一回到构造时捕获的 UI 线程上下文，ViewModel 因此不需要碰 Dispatcher。
/// </summary>
public sealed class ChatConnection : IAsyncDisposable
{
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private HubConnection? _hub;

    /// <summary>收到别人发来的消息（已在 UI 线程上触发）。</summary>
    public event Action<IncomingChatMessage>? MessageReceived;

    /// <summary>连接状态文案（已在 UI 线程上触发）。</summary>
    public event Action<string>? StateChanged;

    public bool IsConnected => _hub?.State == HubConnectionState.Connected;

    public async Task ConnectAsync(Session session)
    {
        await DisposeHubAsync().ConfigureAwait(false);

        var hub = new HubConnectionBuilder()
            .WithUrl($"{session.BaseUrl}/chatHub?userId={Uri.EscapeDataString(session.UserId)}&token={Uri.EscapeDataString(session.Token)}")
            .WithAutomaticReconnect()
            .Build();

        hub.On<IncomingChatMessage>("ReceiveMessage", message => Post(() => MessageReceived?.Invoke(message)));
        hub.Reconnecting += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接正在重连…"));
            return Task.CompletedTask;
        };
        hub.Reconnected += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接已恢复"));
            return Task.CompletedTask;
        };
        hub.Closed += _ =>
        {
            Post(() => StateChanged?.Invoke("实时连接已断开"));
            return Task.CompletedTask;
        };

        _hub = hub;
        await hub.StartAsync().ConfigureAwait(false);
        Post(() => StateChanged?.Invoke("实时聊天已连接"));
    }

    /// <summary>发送私聊消息，返回 null 表示成功，否则是给用户看的原因。</summary>
    public async Task<string?> SendPrivateMessageAsync(Session session, string toUserId, string content)
    {
        if (_hub is null || _hub.State != HubConnectionState.Connected)
        {
            return "实时连接未建立，请确认服务端正在运行后重新登录。";
        }

        try
        {
            await _hub.InvokeAsync("SendPrivateMessage", session.UserId, session.Token, toUserId, content).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public async ValueTask DisposeAsync() => await DisposeHubAsync().ConfigureAwait(false);

    private async Task DisposeHubAsync()
    {
        if (_hub is null)
        {
            return;
        }

        await _hub.DisposeAsync().ConfigureAwait(false);
        _hub = null;
    }

    /// <summary>把回调切回 UI 线程；没有 UI 上下文（例如单测）时直接执行。</summary>
    private void Post(Action action)
    {
        if (_uiContext is null || (SynchronizationContext.Current == _uiContext))
        {
            action();
            return;
        }

        _uiContext.Post(_ => action(), null);
    }
}
