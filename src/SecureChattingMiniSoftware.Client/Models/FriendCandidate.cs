namespace SecureChattingMiniSoftware.Models;

/// <summary>
/// 按唯一 ID 搜到的陌生账号。刻意和 <see cref="ContactItem"/> 分开：
/// 它还没成为好友，只是“搜索结果”，加好友成功后才进联系人列表。
/// </summary>
public sealed class FriendCandidate
{
    public FriendCandidate(string userId, string nickname)
    {
        UserId = userId;
        Name = string.IsNullOrWhiteSpace(nickname) ? userId : nickname.Trim();
        Initial = Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    }

    public string UserId { get; }

    public string Name { get; }

    public string Initial { get; }
}
