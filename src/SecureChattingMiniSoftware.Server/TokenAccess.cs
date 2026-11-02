namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 从 <c>Authorization: Bearer &lt;token&gt;</c> 取会话 Token。
/// 之所以不用 URL 查询串：Token 出现在 URL 里就会被访问日志、代理日志、浏览器历史记录一起记下来。
/// </summary>
public static class TokenAccess
{
    private const string BearerPrefix = "Bearer ";

    public static string? ReadToken(HttpContext? httpContext)
    {
        var header = httpContext?.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header[BearerPrefix.Length..].Trim();
        return token.Length == 0 ? null : token;
    }
}
