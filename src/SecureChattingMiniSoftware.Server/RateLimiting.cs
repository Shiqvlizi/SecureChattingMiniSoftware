using System.Threading.RateLimiting;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 登录取 Token 这类敏感端点的按 IP 限流：每分钟 30 次，超出直接 429。
/// 单独放一层，是因为它属于“防扫描策略”，不属于任何一个业务接口；
/// 定向撞库由 <see cref="LoginThrottle"/> 按账号维度再挡一层。
/// </summary>
public static class RateLimiting
{
    public const string AuthPolicy = "auth";

    private const int PermitLimitPerMinute = 30;

    public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(AuthPolicy, httpContext => RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = PermitLimitPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
        });

        return services;
    }
}
