namespace SecureChattingMiniSoftware.Models;

/// <summary>
/// 聊天窗口里的一条消息。微充血：时间格式、三种工厂方法放在自己身上，View 只负责绑。
/// </summary>
public sealed record ChatMessageItem(
    string Sender,
    string Content,
    bool IsMine,
    bool IsSystem,
    DateTimeOffset Time)
{
    public string TimeText => Time.ToLocalTime().ToString("HH:mm");

    public static ChatMessageItem Mine(string sender, string content)
        => new(sender, content, IsMine: true, IsSystem: false, DateTimeOffset.Now);

    public static ChatMessageItem Other(string sender, string content)
        => new(sender, content, IsMine: false, IsSystem: false, DateTimeOffset.Now);

    public static ChatMessageItem System(string content)
        => new("系统", content, IsMine: false, IsSystem: true, DateTimeOffset.Now);
}
