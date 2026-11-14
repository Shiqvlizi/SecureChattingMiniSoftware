namespace SecureChattingMiniSoftware.Models;

// 纯传输对象：和服务端 Contracts.cs 里的 record 一一对应，保持无行为，别硬塞逻辑。
// 注意：会话 Token 走 Authorization 请求头，不放在 URL 或请求体里（避免进日志）。

public sealed record RegisterUserRequest(string Nickname, string Password);

public sealed record RegisterUserResponse(string UserId, string Nickname);

public sealed record LoginUserRequest(string UserId, string Password);

public sealed record LoginUserResponse(string UserId, string SessionToken, string Nickname);

public sealed record UserProfileResponse(string UserId, string Nickname, string? PublicKey);

/// <summary>按昵称找回账号的一条结果（登录页用）。</summary>
public sealed record UserLookupResult(string UserId, string Nickname, DateTimeOffset CreatedAt);

public sealed record PublishPublicKeyRequest(string UserId, string PublicKey);

public sealed record ApiError(string Message);

/// <summary>发送好友申请。Status：pending = 等对方同意，accepted = 对方申请过你，直接成为好友。</summary>
public sealed record SendFriendRequestRequest(string RequesterUserId, string TargetUserId);

public sealed record FriendRequestResult(string Status, UserProfileResponse? Friend);

public sealed record IncomingFriendRequest(
    string RequesterUserId,
    string Nickname,
    string? PublicKey,
    DateTimeOffset CreatedAt);

/// <summary>好友申请被拒绝的通知（服务端主动推给申请人）。</summary>
public sealed record FriendRequestRejected(string ByUserId, string ByNickname);

/// <summary>
/// 一条加密消息的信封（与服务端同名 record 对应）。
/// 服务端只转发这四个 Base64 字段，看不到正文，也看不到 AES 会话密钥。
/// </summary>
public sealed record EncryptedPayload(string CipherText, string EncryptedKey, string Nonce, string Tag);

/// <summary>SignalR 上收到的原始密文消息；解密后由 <see cref="Services.ChatConnection"/> 转成 IncomingChatMessage。</summary>
public sealed record IncomingEncryptedMessage(
    string FromUserId,
    string FromNickname,
    string ToUserId,
    EncryptedPayload Payload,
    DateTimeOffset SentAt);

/// <summary>解密后的消息，ViewModel 只认识这个。</summary>
public sealed record IncomingChatMessage(
    string FromUserId,
    string FromNickname,
    string ToUserId,
    string Content,
    DateTimeOffset SentAt);
