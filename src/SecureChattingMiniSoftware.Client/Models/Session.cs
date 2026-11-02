namespace SecureChattingMiniSoftware.Models;

/// <summary>
/// 登录成功后的会话。由认证页产生、交给聊天页使用，后续每个请求都带着它。
/// <see cref="ServerScheme"/> 支持 http / https（SignalR 会自动用 ws / wss）。
/// </summary>
public sealed record Session(
    string UserId,
    string Nickname,
    string Token,
    string ServerScheme,
    string ServerHost,
    int ServerPort)
{
    public string BaseUrl => $"{ServerScheme}://{ServerHost}:{ServerPort}";
}
