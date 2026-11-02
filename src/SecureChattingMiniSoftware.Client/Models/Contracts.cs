namespace SecureChattingMiniSoftware.Models;

// 纯传输对象：和服务端 Program.cs 里的 record 一一对应，保持无行为，别硬塞逻辑。

public sealed record RegisterUserRequest(string Nickname, string Password);

public sealed record RegisterUserResponse(string UserId, string Nickname);

public sealed record LoginUserRequest(string UserId, string Password);

public sealed record LoginUserResponse(string UserId, string SessionToken, string Nickname);

public sealed record UserProfileResponse(string UserId, string Nickname);

public sealed record IncomingChatMessage(
    string FromUserId,
    string FromNickname,
    string ToUserId,
    string Content,
    DateTimeOffset SentAt);
