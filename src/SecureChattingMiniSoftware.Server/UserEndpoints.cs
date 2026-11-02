namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 用户相关 HTTP 接口的映射。这里的代码只做三件事：校验入参、调用存储层、把结果翻译成 HTTP 状态码。
/// 鉴权用 <see cref="SessionStore"/> 判 Token，业务数据用 <see cref="UserStore"/>，两者互不认识。
/// </summary>
public static class UserEndpoints
{
    public static void MapUserEndpoints(this WebApplication app)
    {
        app.MapGet("/", () => Results.Ok(new
        {
            Name = "SecureChattingMiniSoftware.Server",
            Status = "Running",
            Tip = "客户端只需要服务器地址和端口。生产环境请使用 HTTPS、限流和防爆破策略。"
        }));

        app.MapPost("/api/users/register", async (RegisterUserRequest request, UserStore users) =>
        {
            if (string.IsNullOrWhiteSpace(request.Nickname))
            {
                return Results.BadRequest(new ApiError("昵称不能为空。"));
            }

            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 6)
            {
                return Results.BadRequest(new ApiError("用户密码至少需要 6 位。"));
            }

            var user = await users.RegisterAsync(request.Nickname.Trim(), request.Password);
            return Results.Ok(new RegisterUserResponse(user.UserId, user.Nickname));
        }).RequireRateLimiting(RateLimiting.AuthPolicy);

        app.MapPost("/api/users/login", (LoginUserRequest request, UserStore users, SessionStore sessions) =>
        {
            var userId = request.UserId?.Trim() ?? string.Empty;
            if (!users.VerifyPassword(userId, request.Password ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var token = sessions.Create(userId);
            return Results.Ok(new LoginUserResponse(userId, token, users.GetNickname(userId) ?? userId));
        }).RequireRateLimiting(RateLimiting.AuthPolicy);

        app.MapGet("/api/users/{userId}", (string userId, UserStore users) =>
        {
            var profile = users.GetProfile(userId.Trim());
            return profile is null ? Results.NotFound() : Results.Ok(profile);
        });

        app.MapPost("/api/users/nickname", async (ChangeNicknameRequest request, UserStore users, SessionStore sessions) =>
        {
            var userId = request.UserId?.Trim() ?? string.Empty;
            var newNickname = request.NewNickname?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(newNickname) || !sessions.IsValid(userId, request.SessionToken?.Trim() ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var ok = await users.ChangeNicknameAsync(userId, newNickname);
            return ok ? Results.Ok() : Results.Unauthorized();
        });

        // 客户端登录后上传自己的 RSA 公钥（私钥永远不出客户端）。
        app.MapPost("/api/users/public-key", async (PublishPublicKeyRequest request, UserStore users, SessionStore sessions) =>
        {
            var userId = request.UserId?.Trim() ?? string.Empty;
            var publicKey = request.PublicKey ?? string.Empty;

            if (string.IsNullOrWhiteSpace(publicKey) || !sessions.IsValid(userId, request.SessionToken?.Trim() ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var ok = await users.SetPublicKeyAsync(userId, publicKey);
            return ok ? Results.Ok() : Results.Unauthorized();
        });
    }
}
