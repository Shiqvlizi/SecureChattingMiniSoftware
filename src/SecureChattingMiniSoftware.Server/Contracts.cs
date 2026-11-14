namespace SecureChattingMiniSoftware.Server;

// 线上协议：客户端和服务端各有一份同名 record，改字段时两边一起改。

public sealed record RegisterUserRequest(string Nickname, string Password);

public sealed record RegisterUserResponse(string UserId, string Nickname);

public sealed record LoginUserRequest(string UserId, string Password);

public sealed record LoginUserResponse(string UserId, string SessionToken, string Nickname);

public sealed record UserProfileResponse(string UserId, string Nickname, string? PublicKey);

/// <summary>按昵称找回账号时返回的一条结果（只给登录页用，不带公钥）。</summary>
public sealed record UserLookupResult(string UserId, string Nickname, DateTimeOffset CreatedAt);

public sealed record ChangeNicknameRequest(string UserId, string NewNickname);

public sealed record PublishPublicKeyRequest(string UserId, string PublicKey);

public sealed record ApiError(string Message);

/// <summary>发送好友申请。Status 为 pending（等对方同意）或 accepted（对方申请过你，直接成为好友）。</summary>
public sealed record SendFriendRequestRequest(string RequesterUserId, string TargetUserId);

public sealed record FriendRequestResult(string Status, UserProfileResponse? Friend);

public sealed record IncomingFriendRequest(
    string RequesterUserId,
    string Nickname,
    string? PublicKey,
    DateTimeOffset CreatedAt);

/// <summary>好友申请被拒绝时推给申请人的一句话（带拒绝方昵称，界面可以直接显示）。</summary>
public sealed record FriendRequestRejected(string ByUserId, string ByNickname);

/// <summary>
/// 一条加密消息的信封，服务端只负责转发这四个 Base64 字段：
/// CipherText = AES-GCM 密文，EncryptedKey = 用接收方 RSA 公钥加密的会话密钥，
/// Nonce / Tag = AES-GCM 参数。服务端拿不到明文，也拿不到会话密钥。
/// </summary>
public sealed record EncryptedPayload(string CipherText, string EncryptedKey, string Nonce, string Tag);

public sealed record ChatDeliveryMessage(
    string FromUserId,
    string FromNickname,
    string ToUserId,
    EncryptedPayload Payload,
    DateTimeOffset SentAt);
