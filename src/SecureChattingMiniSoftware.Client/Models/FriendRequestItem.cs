namespace SecureChattingMiniSoftware.Models;

/// <summary>
/// 侧栏里一条待处理的好友申请。刻意和 <see cref="ContactItem"/> 分开：
/// 申请还没通过，不应该出现在会话列表里，也没有公钥可用。
/// </summary>
public sealed class FriendRequestItem
{
    public FriendRequestItem(string userId, string nickname)
    {
        UserId = userId;
        Name = string.IsNullOrWhiteSpace(nickname) ? userId : nickname.Trim();
        Initial = Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    }

    public string UserId { get; }

    public string Name { get; }

    public string Initial { get; }

    public static FriendRequestItem FromIncoming(IncomingFriendRequest request)
        => new(request.RequesterUserId, request.Nickname);
}
