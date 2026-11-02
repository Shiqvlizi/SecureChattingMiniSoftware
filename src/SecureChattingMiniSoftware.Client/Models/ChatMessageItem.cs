namespace SecureChattingMiniSoftware.Models;

/// <summary>自己发出的消息的投递状态。收到的消息永远是 None。</summary>
public enum MessageDeliveryState
{
    None,
    Sending,
    Sent,
    Failed
}

/// <summary>
/// 聊天窗口里的一条消息。微充血：时间格式、投递状态文案、三种工厂方法都放在自己身上，View 只负责绑。
/// </summary>
public sealed record ChatMessageItem(
    string Sender,
    string Content,
    bool IsMine,
    bool IsSystem,
    DateTimeOffset Time,
    MessageDeliveryState Delivery = MessageDeliveryState.None,
    string? Failure = null)
{
    public string TimeText => Time.ToLocalTime().ToString("HH:mm");

    public bool IsPending => Delivery == MessageDeliveryState.Sending;

    public bool IsFailed => Delivery == MessageDeliveryState.Failed;

    public bool HasDeliveryNote => IsPending || IsFailed;

    public string DeliveryText => Delivery switch
    {
        MessageDeliveryState.Sending => "发送中…",
        MessageDeliveryState.Failed => string.IsNullOrWhiteSpace(Failure) ? "发送失败" : $"发送失败：{Failure}",
        _ => string.Empty
    };

    public static ChatMessageItem Mine(string sender, string content)
        => new(sender, content, IsMine: true, IsSystem: false, DateTimeOffset.Now, MessageDeliveryState.Sending);

    public static ChatMessageItem Other(string sender, string content)
        => new(sender, content, IsMine: false, IsSystem: false, DateTimeOffset.Now);

    public static ChatMessageItem System(string content)
        => new("系统", content, IsMine: false, IsSystem: true, DateTimeOffset.Now);
}
