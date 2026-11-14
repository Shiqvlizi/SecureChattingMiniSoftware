using Microsoft.AspNetCore.SignalR;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 实时聊天入口，职责只有五件：连上来时验 Token 并分组、把密文信封按目标用户转发、
/// 对方不在线就排队、上线后把排队的密文原样交还、挡掉发得太频繁的请求。
/// 业务规则（谁在线、消息怎么存、频率怎么算）都在独立服务里。
/// </summary>
public sealed class ChatHub(
    SessionStore sessions,
    UserStore users,
    FriendStore friends,
    PresenceTracker presence,
    MessageStore messages,
    MessageRateLimiter throttle) : Hub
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

        // 同一个账号只保留最新一次登录的 Token，别处重新登录会让这条连接上的发送失效。
        // 必须抛错而不是静默 return：否则客户端会显示“已发送”，而消息其实被丢掉了。
        if (!sessions.IsValid(senderUserId, token))
        {
            throw new HubException("登录状态已失效（该账号在别处重新登录过），请重新登录。");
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

        // 只允许好友之间互发。删好友之后列表里还留着对方，但消息发不出去（客户端会显示红色感叹号），
        // 重新加回好友后自动恢复正常。
        if (!friends.AreFriends(senderUserId, targetUserId))
        {
            throw new HubException("对方已不是你的好友，消息未发送。");
        }

        // 频率限制放在最后：先确认这是一条“合法可投递”的消息，再吃额度，避免畸形请求把人卡死
        if (!throttle.TryAcquire(senderUserId))
        {
            throw new HubException($"发送太频繁，请 {MessageRateLimiter.WindowSeconds} 秒后再试。");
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
