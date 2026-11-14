using Microsoft.AspNetCore.SignalR;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 好友 / 好友申请变化的实时通知。只发一个“变了，自己去刷新”的信号，不带数据：
/// 服务端不用维护增量格式，客户端也不会有两套真相。没连上的用户收不到，登录时会全量拉一次。
/// </summary>
public sealed class FriendshipNotifier(IHubContext<ChatHub> hub)
{
    public Task NotifyAsync(string userId)
        => hub.Clients.Group(ChatGroups.User(userId)).SendAsync("SocialChanged");

    /// <summary>
    /// 拒绝好友申请：这个动作不会让申请人那边“刷新”出任何变化（申请本来就不在他列表里），
    /// 所以单独发一条带昵称的通知，让他知道是被拒了而不是对方没看见。
    /// </summary>
    public Task NotifyFriendRequestRejectedAsync(string requesterUserId, string byUserId, string byNickname)
        => hub.Clients.Group(ChatGroups.User(requesterUserId))
            .SendAsync("FriendRequestRejected", new FriendRequestRejected(byUserId, byNickname));
}
