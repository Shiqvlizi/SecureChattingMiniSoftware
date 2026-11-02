using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 服务端 HTTP 接口（注册 / 登录 / 查资料）。ViewModel 只跟它打交道，
/// HttpClient 和 JSON 序列化细节都收在这里。
/// </summary>
public sealed class ServerApi(HttpClient http)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<ApiResult<RegisterUserResponse>> RegisterAsync(
        string host, int port, string nickname, string password, CancellationToken cancellationToken = default)
        => PostAsync<RegisterUserResponse>(
            Url(host, port, "/api/users/register"),
            new RegisterUserRequest(nickname, password),
            cancellationToken);

    public Task<ApiResult<LoginUserResponse>> LoginAsync(
        string host, int port, string userId, string password, CancellationToken cancellationToken = default)
        => PostAsync<LoginUserResponse>(
            Url(host, port, "/api/users/login"),
            new LoginUserRequest(userId, password),
            cancellationToken);

    /// <summary>登录后把自己的公钥交给服务端保存，别人才能给你加密。返回 null 表示成功。</summary>
    public async Task<string?> PublishPublicKeyAsync(
        string host, int port, string userId, string token, string publicKey, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await http
                .PostAsJsonAsync(
                    Url(host, port, "/api/users/public-key"),
                    new PublishPublicKeyRequest(userId, token, publicKey),
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);

            return response.IsSuccessStatusCode ? null : $"服务端返回 {response.StatusCode}";
        }
        catch (HttpRequestException ex)
        {
            return $"无法连接服务端：{ex.Message}";
        }
        catch (TaskCanceledException)
        {
            return "请求超时。";
        }
    }

    public async Task<ApiResult<UserProfileResponse>> GetProfileAsync(
        string host, int port, string userId, CancellationToken cancellationToken = default)
    {
        try
        {
            var profile = await http
                .GetFromJsonAsync<UserProfileResponse>(Url(host, port, $"/api/users/{Uri.EscapeDataString(userId)}"), JsonOptions, cancellationToken)
                .ConfigureAwait(false);

            return profile is null
                ? ApiResult<UserProfileResponse>.Fail("服务端没有返回用户资料。")
                : ApiResult<UserProfileResponse>.Ok(profile);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return ApiResult<UserProfileResponse>.Fail("未找到该用户，请确认唯一 ID 是否正确。", 404);
        }
        catch (HttpRequestException ex)
        {
            return ApiResult<UserProfileResponse>.Fail($"无法连接服务端：{ex.Message}", ToStatus(ex));
        }
        catch (TaskCanceledException)
        {
            return ApiResult<UserProfileResponse>.Fail("请求超时。");
        }
        catch (JsonException)
        {
            return ApiResult<UserProfileResponse>.Fail("服务端返回的数据格式不正确。");
        }
    }

    private async Task<ApiResult<T>> PostAsync<T>(string url, object payload, CancellationToken cancellationToken) where T : class
    {
        try
        {
            using var response = await http.PostAsJsonAsync(url, payload, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Fail($"服务端返回 {response.StatusCode}", (int)response.StatusCode);
            }

            var value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken).ConfigureAwait(false);
            return value is null ? ApiResult<T>.Fail("服务端没有返回数据。") : ApiResult<T>.Ok(value);
        }
        catch (HttpRequestException ex)
        {
            return ApiResult<T>.Fail($"无法连接服务端：{ex.Message}", ToStatus(ex));
        }
        catch (TaskCanceledException)
        {
            return ApiResult<T>.Fail("请求超时。");
        }
        catch (JsonException)
        {
            return ApiResult<T>.Fail("服务端返回的数据格式不正确。");
        }
    }

    private static int? ToStatus(HttpRequestException ex) => ex.StatusCode is { } status ? (int)status : null;

    private static string Url(string host, int port, string path) => $"http://{host.Trim()}:{port}{path}";
}
