using CommunityToolkit.Mvvm.ComponentModel;

namespace SecureChattingMiniSoftware.Models;

/// <summary>
/// 联系人。微充血：首字母、未读数文案这类纯推导逻辑放在自己身上，
/// 但颜色/画刷属于 View，这里不出现任何 UI 类型。
/// </summary>
public sealed partial class ContactItem : ObservableObject
{
    [ObservableProperty]
    private string _status = string.Empty;

    /// <summary>未读消息数。当前会话被选中时收到消息会直接清零。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    [NotifyPropertyChangedFor(nameof(UnreadText))]
    private int _unreadCount;

    public ContactItem(string userId, string name)
    {
        UserId = userId;
        Name = string.IsNullOrWhiteSpace(name) ? userId : name.Trim();
        Initial = Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
        Status = "点击开始聊天";
    }

    public string UserId { get; }

    public string Name { get; }

    /// <summary>头像上显示的首字（中文取第一个字，英文取首字母）。</summary>
    public string Initial { get; }

    /// <summary>对方的 RSA 公钥（Base64）。好友资料里带回来；为空说明对方还没登录上传过公钥。</summary>
    public string? PublicKey { get; set; }

    /// <summary>
    /// 是不是“服务端确认过的好友”。历史记录、陌生人消息补进来的联系人这一项是 false，
    /// 刷新好友列表时只摘掉 true 的那些，避免误删本地补进来的联系人。
    /// </summary>
    public bool IsFriend { get; set; }

    public bool HasUnread => UnreadCount > 0;

    /// <summary>超过 99 条就显示 99+，避免侧栏被撑开。</summary>
    public string UnreadText => UnreadCount > 99 ? "99+" : UnreadCount.ToString();

    public static ContactItem FromProfile(UserProfileResponse profile)
        => new(profile.UserId, profile.Nickname) { PublicKey = profile.PublicKey };
}
