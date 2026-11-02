namespace SecureChattingMiniSoftware.Server;

// 线上协议：客户端和服务端各有一份同名 record，改字段时两边一起改。

public sealed record RegisterUserRequest(string Nickname, string Password);

public sealed record RegisterUserResponse(string UserId, string Nickname);

public sealed record LoginUserRequest(string UserId, string Password);

public sealed record LoginUserResponse(string UserId, string SessionToken, string Nickname);

public sealed record UserProfileResponse(string UserId, string Nickname, string? PublicKey);

public sealed record ChangeNicknameRequest(string UserId, string NewNickname);

public sealed record PublishPublicKeyRequest(string UserId, string PublicKey);

public sealed record AddFriendRequest(string OwnerUserId, string FriendUserId);

public sealed record ApiError(string Message);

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
