namespace SecureChattingMiniSoftware.Server;

/// <summary>SignalR 分组命名。抽出来是因为 Hub 和通知器必须用同一套命名，写两遍迟早不一致。</summary>
public static class ChatGroups
{
    public static string User(string userId) => $"user:{userId}";
}
