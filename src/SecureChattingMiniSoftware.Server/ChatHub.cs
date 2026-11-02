using Microsoft.AspNetCore.SignalR;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 实时聊天入口，职责只有三件：连上来时验 Token 并分组、把密文信封按目标用户转发、挡掉畸形信封。
/// 业务规则（谁在线、消息怎么存）以后要加的话，应该进独立服务，别往这里堆。
/// </summary>
public sealed class ChatHub(SessionStore sessions, UserStore users) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var httpContext = Context.GetHttpContext();
        var userId = httpContext?.Request.Query["userId"].ToString();
        var token = httpContext?.Request.Query["token"].ToString();

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token) || !sessions.IsValid(userId, token))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        await base.OnConnectedAsync();
    }

    /// <summary>转发一条已加密的私聊消息。服务端看不懂 payload，也不该尝试去懂。</summary>
    public async Task SendPrivateMessage(string userId, string token, string toUserId, EncryptedPayload payload)
    {
        if (!sessions.IsValid(userId, token))
        {
            return;
        }

        if (!ChatLimits.IsWellFormed(payload))
        {
            throw new HubException("消息格式或长度不符合协议。");
        }

        var targetUserId = toUserId?.Trim();
        if (string.IsNullOrEmpty(targetUserId) || !users.Exists(targetUserId))
        {
            return;
        }

        var nickname = users.GetNickname(userId) ?? userId;
        var message = new ChatDeliveryMessage(userId, nickname, targetUserId, payload!, DateTimeOffset.UtcNow);
        await Clients.Group(UserGroup(targetUserId)).SendAsync("ReceiveMessage", message);
    }

    private static string UserGroup(string userId) => $"user:{userId}";
}
