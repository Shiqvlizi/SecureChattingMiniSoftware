using System.Threading.RateLimiting;

namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 登录/注册这类敏感端点的限流：按来源 IP 每分钟 10 次，超出直接 429。
/// 单独放一层，是因为它属于“防爆破策略”，不属于任何一个业务接口。
/// </summary>
public static class RateLimiting
{
    public const string AuthPolicy = "auth";

    private const int PermitLimitPerMinute = 10;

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
