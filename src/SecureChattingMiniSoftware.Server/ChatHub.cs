using Microsoft.AspNetCore.SignalR;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 实时聊天入口，职责只有四件：连上来时验 Token 并分组、把密文信封按目标用户转发、
/// 对方不在线就排队、上线后把排队的密文原样交还。业务规则（谁在线、消息怎么存）都在独立服务里。
/// </summary>
public sealed class ChatHub(
    SessionStore sessions,
    UserStore users,
    PresenceTracker presence,
    MessageStore messages) : Hub
{
    private const string UserIdItem = "userId";

    public override async Task OnConnectedAsync()
    {
        var httpContext = Context.GetHttpContext();
        var userId = UserIds.Normalize(httpContext?.Request.Query["userId"].ToString());
        var token = TokenAccess.ReadToken(httpContext);

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token) || !sessions.IsValid(userId, token))
        {
            Context.Abort();
            return;
        }

        // 记住这条连接属于谁，后面取离线消息不用再让客户端自报身份
        Context.Items[UserIdItem] = userId;
        presence.Add(userId);

        await Groups.AddToGroupAsync(Context.ConnectionId, ChatGroups.User(userId));
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue(UserIdItem, out var value) && value is string userId)
        {
            presence.Remove(userId);
            Context.Items.Remove(UserIdItem);
        }

        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>转发一条已加密的私聊消息。对方不在线就排队，等他自己连上来取。</summary>
    public async Task SendPrivateMessage(string userId, string token, string toUserId, EncryptedPayload payload)
    {
        var senderUserId = UserIds.Normalize(userId);
        if (!sessions.IsValid(senderUserId, token))
        {
            return;
        }

        if (!ChatLimits.IsWellFormed(payload))
        {
            throw new HubException("消息格式或长度不符合协议。");
        }

        var targetUserId = UserIds.Normalize(toUserId);
        if (string.IsNullOrEmpty(targetUserId) || !users.Exists(targetUserId))
        {
            return;
        }

        var nickname = users.GetNickname(senderUserId) ?? senderUserId;
        var message = new ChatDeliveryMessage(senderUserId, nickname, targetUserId, payload!, DateTimeOffset.UtcNow);

        if (!presence.IsOnline(targetUserId))
        {
            await messages.EnqueueAsync(targetUserId, message);
            return;
        }

        await Clients.Group(ChatGroups.User(targetUserId)).SendAsync("ReceiveMessage", message);
    }

    /// <summary>客户端连上后调一次：取走排队的离线消息（取出即删除）。身份来自连接本身，不接受自报。</summary>
    public async Task<ChatDeliveryMessage[]> GetPendingMessages()
    {
        if (!Context.Items.TryGetValue(UserIdItem, out var value) || value is not string userId)
        {
            return [];
        }

        return await messages.TakeAsync(userId);
    }
}
