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
}
