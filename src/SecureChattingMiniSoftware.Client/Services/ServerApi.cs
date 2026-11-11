using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.Services;

/// <summary>
/// 服务端 HTTP 接口。ViewModel 只跟它打交道，HttpClient、JSON、Bearer 头这些细节都收在这里。
/// 服务端返回的错误文案（例如“账号被锁定”）会被解出来直接给界面用。
/// </summary>
public sealed class ServerApi(HttpClient http)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<ApiResult<RegisterUserResponse>> RegisterAsync(
        string baseUrl, string nickname, string password, CancellationToken cancellationToken = default)
        => SendForResultAsync<RegisterUserResponse>(
            Request(HttpMethod.Post, baseUrl, "/api/users/register", new RegisterUserRequest(nickname, password)),
            cancellationToken);

    public Task<ApiResult<LoginUserResponse>> LoginAsync(
        string baseUrl, string userId, string password, CancellationToken cancellationToken = default)
        => SendForResultAsync<LoginUserResponse>(
            Request(HttpMethod.Post, baseUrl, "/api/users/login", new LoginUserRequest(userId, password)),
            cancellationToken);

    public Task<ApiResult<UserProfileResponse>> GetProfileAsync(
        string baseUrl, string userId, CancellationToken cancellationToken = default)
        => SendForResultAsync<UserProfileResponse>(
            Request(HttpMethod.Get, baseUrl, $"/api/users/{Uri.EscapeDataString(userId)}"),
            cancellationToken);

    /// <summary>按昵称找回唯一 ID（登录页在没登录时用，所以不带 Token）。</summary>
    public Task<ApiResult<List<UserLookupResult>>> LookupByNicknameAsync(
        string baseUrl, string nickname, CancellationToken cancellationToken = default)
        => SendForResultAsync<List<UserLookupResult>>(
            Request(HttpMethod.Get, baseUrl, $"/api/users/lookup-by-nickname?nickname={Uri.EscapeDataString(nickname)}"),
            cancellationToken);

    public async Task<ApiResult<List<UserProfileResponse>>> GetFriendsAsync(
        string baseUrl, string userId, string token, CancellationToken cancellationToken = default)
        => await SendForResultAsync<List<UserProfileResponse>>(
            Request(HttpMethod.Get, baseUrl, $"/api/users/{Uri.EscapeDataString(userId)}/friends", token: token),
            cancellationToken).ConfigureAwait(false);

    /// <summary>发送好友申请。返回的 Status 为 pending（等对方同意）或 accepted（对方也申请过你，直接成为好友）。</summary>
    public Task<ApiResult<FriendRequestResult>> SendFriendRequestAsync(
        string baseUrl, string requesterUserId, string token, string targetUserId, CancellationToken cancellationToken = default)
        => SendForResultAsync<FriendRequestResult>(
            Request(HttpMethod.Post, baseUrl, "/api/users/friend-requests", new SendFriendRequestRequest(requesterUserId, targetUserId), token),
            cancellationToken);

    public Task<ApiResult<List<IncomingFriendRequest>>> GetFriendRequestsAsync(
        string baseUrl, string userId, string token, CancellationToken cancellationToken = default)
        => SendForResultAsync<List<IncomingFriendRequest>>(
            Request(HttpMethod.Get, baseUrl, $"/api/users/{Uri.EscapeDataString(userId)}/friend-requests", token: token),
            cancellationToken);

    public Task<ApiResult<UserProfileResponse>> AcceptFriendRequestAsync(
        string baseUrl, string userId, string token, string requesterUserId, CancellationToken cancellationToken = default)
        => SendForResultAsync<UserProfileResponse>(
            Request(
                HttpMethod.Post,
                baseUrl,
                $"/api/users/{Uri.EscapeDataString(userId)}/friend-requests/{Uri.EscapeDataString(requesterUserId)}/accept",
                token: token),
            cancellationToken);

    public Task<string?> RejectFriendRequestAsync(
        string baseUrl, string userId, string token, string requesterUserId, CancellationToken cancellationToken = default)
        => SendNoContentAsync(
            Request(
                HttpMethod.Post,
                baseUrl,
                $"/api/users/{Uri.EscapeDataString(userId)}/friend-requests/{Uri.EscapeDataString(requesterUserId)}/reject",
                token: token),
            cancellationToken);

    /// <summary>删除好友（幂等）。返回 null 表示成功。</summary>
    public Task<string?> RemoveFriendAsync(
        string baseUrl, string userId, string token, string friendUserId, CancellationToken cancellationToken = default)
        => SendNoContentAsync(
            Request(HttpMethod.Delete, baseUrl, $"/api/users/{Uri.EscapeDataString(userId)}/friends/{Uri.EscapeDataString(friendUserId)}", token: token),
            cancellationToken);

    /// <summary>登录后把自己的公钥交给服务端保存，别人才能给你加密。返回 null 表示成功。</summary>
    public Task<string?> PublishPublicKeyAsync(
        string baseUrl, string userId, string token, string publicKey, CancellationToken cancellationToken = default)
        => SendNoContentAsync(
            Request(HttpMethod.Post, baseUrl, "/api/users/public-key", new PublishPublicKeyRequest(userId, publicKey), token),
            cancellationToken);

    private static HttpRequestMessage Request(HttpMethod method, string baseUrl, string path, object? body = null, string? token = null)
    {
        var request = new HttpRequestMessage(method, $"{baseUrl.TrimEnd('/')}{path}");

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }

        return request;
    }

    private async Task<ApiResult<T>> SendForResultAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken) where T : class
    {
        var (value, error, statusCode) = await SendAsync<T>(request, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ApiResult<T>.Fail(error, statusCode);
        }

        if (value is null)
        {
            return ApiResult<T>.Fail("服务端没有返回数据。", statusCode);
        }

        return ApiResult<T>.Ok(value);
    }

    /// <summary>发请求并解出 JSON；错误统一翻译成一句能直接展示给用户的话。</summary>
    private async Task<(T? Value, string? Error, int? StatusCode)> SendAsync<T>(
        HttpRequestMessage request, CancellationToken cancellationToken) where T : class
    {
        try
        {
            using (request)
            using (var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false))
            {
                var statusCode = (int)response.StatusCode;

                if (!response.IsSuccessStatusCode)
                {
                    return (null, await DescribeErrorAsync(response, cancellationToken).ConfigureAwait(false), statusCode);
                }

                if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)
                {
                    return (null, null, statusCode);
                }

                var value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken).ConfigureAwait(false);
                return (value, null, statusCode);
            }
        }
        catch (HttpRequestException ex)
        {
            return (null, $"无法连接服务端：{ex.Message}", null);
        }
        catch (TaskCanceledException)
        {
            return (null, "请求超时。", null);
        }
        catch (JsonException)
        {
            return (null, "服务端返回的数据格式不正确。", null);
        }
    }

    private async Task<string?> SendNoContentAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var (_, error, _) = await SendAsync<object>(request, cancellationToken).ConfigureAwait(false);
        return error;
    }

    private static async Task<string> DescribeErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ApiError>(JsonOptions, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(error?.Message))
            {
                return error.Message;
            }
        }
        catch (JsonException)
        {
            // 服务端没按 ApiError 返回（例如 404 空响应），退回到状态码描述。
        }
        catch (NotSupportedException)
        {
            // 响应不是 JSON。
        }

        return $"服务端返回 {(int)response.StatusCode}（{response.StatusCode}）";
    }
}
