namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// Service 层的返回值。用返回值表达“可预期的失败”（例如密码错、用户不存在），
/// 不把业务失败做成异常，ViewModel 里就不用写一堆 try/catch。
/// </summary>
public readonly record struct ApiResult<T>(T? Value, string? Error, int? StatusCode) where T : class
{
    public bool IsSuccess => Error is null;

    public static ApiResult<T> Ok(T value) => new(value, null, 200);

    public static ApiResult<T> Fail(string error, int? statusCode = null) => new(default, error, statusCode);
}
