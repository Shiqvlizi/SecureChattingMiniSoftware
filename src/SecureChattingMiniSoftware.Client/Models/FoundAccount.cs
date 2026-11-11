namespace SecureChattingMiniSoftware.Models;

/// <summary>
/// 登录页“按昵称找回 ID”的一条结果。做成小模型而不是直接用 DTO，
/// 是因为界面要显示“昵称 · ID · 注册日期”这种拼好的文案（纯推导，不涉及外部协作）。
/// </summary>
public sealed class FoundAccount
{
    public FoundAccount(string userId, string nickname, DateTimeOffset createdAt)
    {
        UserId = userId;
        Nickname = string.IsNullOrWhiteSpace(nickname) ? userId : nickname.Trim();
        CreatedAt = createdAt;
    }

    public string UserId { get; }

    public string Nickname { get; }

    public DateTimeOffset CreatedAt { get; }

    public string Detail => $"{UserId} · 注册于 {CreatedAt.ToLocalTime():yyyy-MM-dd}";
}
