namespace SecureChattingMiniSoftware.Models;

/// <summary>
/// 登录成功后的会话。由认证页产生、交给聊天页使用，后续每个请求都带着它。
/// 这是唯一一处“当前登录态”的载体，没有额外的单例 Context。
/// </summary>
public sealed record Session(
    string UserId,
    string Nickname,
    string Token,
    string ServerHost,
    int ServerPort)
{
    public string BaseUrl => $"http://{ServerHost}:{ServerPort}";
}
