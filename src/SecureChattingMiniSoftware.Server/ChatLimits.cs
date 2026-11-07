namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 聊天协议的长度约束。服务端用它挡掉畸形/超大信封，避免替客户端做无上限的转发。
/// 数值和客户端 ChatViewModel 的上限对应：明文 4000 字 → Base64 密文约 5.4K 字符，留足余量。
/// </summary>
public static class ChatLimits
{
    public const int MaxCipherTextLength = 16_384;
    public const int MaxEncryptedKeyLength = 1_024;
    public const int NonceLength = 16;   // 12 字节 Base64
    public const int TagLength = 24;     // 16 字节 Base64

    /// <summary>每个用户最多排队多少条离线消息，超了丢最旧的。</summary>
    public const int MaxPendingPerUser = 200;

    public static bool IsWellFormed(EncryptedPayload? payload)
    {
        return payload is not null
               && payload.CipherText.Length is > 0 and <= MaxCipherTextLength
               && payload.EncryptedKey.Length is > 0 and <= MaxEncryptedKeyLength
               && payload.Nonce.Length == NonceLength
               && payload.Tag.Length == TagLength;
    }
}
