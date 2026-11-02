namespace SecureChattingMiniSoftware.Server;

/// <summary>
/// 用户与好友相关 HTTP 端点。这里的代码只做三件事：校验入参、调用存储层、把结果翻译成 HTTP 状态码。
/// 鉴权统一走 <c>Authorization: Bearer</c>（见 <see cref="TokenAccess"/>），Token 不出现在 URL 里。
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

        app.MapPost("/api/users/login", (LoginUserRequest request, UserStore users, SessionStore sessions, LoginThrottle throttle) =>
        {
            var userId = UserIds.Normalize(request.UserId);

            if (throttle.IsLocked(userId, out var remaining))
            {
                return Results.Json(
                    new ApiError($"该账号登录失败次数过多，请 {Math.Ceiling(remaining.TotalSeconds)} 秒后再试。"),
                    statusCode: StatusCodes.Status429TooManyRequests);
            }

            if (!users.VerifyPassword(userId, request.Password ?? string.Empty))
            {
                throttle.RecordFailure(userId);
                return Results.Unauthorized();
            }

            throttle.Reset(userId);
            var token = sessions.Create(userId);
            return Results.Ok(new LoginUserResponse(userId, token, users.GetNickname(userId) ?? userId));
        }).RequireRateLimiting(RateLimiting.AuthPolicy);

        app.MapGet("/api/users/{userId}", (string userId, UserStore users) =>
        {
            var profile = users.GetProfile(UserIds.Normalize(userId));
            return profile is null ? Results.NotFound() : Results.Ok(profile);
        });

        app.MapPost("/api/users/nickname", async (ChangeNicknameRequest request, HttpContext http, UserStore users, SessionStore sessions) =>
        {
            var userId = UserIds.Normalize(request.UserId);
            var newNickname = request.NewNickname?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(newNickname) || !sessions.IsValid(userId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var ok = await users.ChangeNicknameAsync(userId, newNickname);
            return ok ? Results.Ok() : Results.Unauthorized();
        });

        // 客户端登录后上传自己的 RSA 公钥（私钥永远不出客户端）。
        app.MapPost("/api/users/public-key", async (PublishPublicKeyRequest request, HttpContext http, UserStore users, SessionStore sessions) =>
        {
            var userId = UserIds.Normalize(request.UserId);
            var publicKey = request.PublicKey ?? string.Empty;

            if (string.IsNullOrWhiteSpace(publicKey) || !sessions.IsValid(userId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var ok = await users.SetPublicKeyAsync(userId, publicKey);
            return ok ? Results.Ok() : Results.Unauthorized();
        });

        // 好友列表：带昵称和公钥，客户端登录后直接用它填联系人列表。
        app.MapGet("/api/users/{userId}/friends", (string userId, HttpContext http, UserStore users, FriendStore friends, SessionStore sessions) =>
        {
            var ownerUserId = UserIds.Normalize(userId);
            if (!sessions.IsValid(ownerUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var profiles = friends.GetFriendIds(ownerUserId)
                .Select(users.GetProfile)
                .Where(profile => profile is not null)
                .ToArray();

            return Results.Ok(profiles);
        });

        app.MapPost("/api/users/friends", async (AddFriendRequest request, HttpContext http, UserStore users, FriendStore friends, SessionStore sessions) =>
        {
            var ownerUserId = UserIds.Normalize(request.OwnerUserId);
            var friendUserId = UserIds.Normalize(request.FriendUserId);

            if (!sessions.IsValid(ownerUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            if (ownerUserId == friendUserId)
            {
                return Results.BadRequest(new ApiError("不能添加自己。"));
            }

            var profile = users.GetProfile(friendUserId);
            if (profile is null)
            {
                return Results.NotFound();
            }

            await friends.AddAsync(ownerUserId, friendUserId);
            return Results.Ok(profile);
        });

        // 删除好友：幂等，删了不存在的也返回 200。
        app.MapDelete("/api/users/{userId}/friends/{friendUserId}", async (string userId, string friendUserId, HttpContext http, FriendStore friends, SessionStore sessions) =>
        {
            var ownerUserId = UserIds.Normalize(userId);
            if (!sessions.IsValid(ownerUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            await friends.RemoveAsync(ownerUserId, UserIds.Normalize(friendUserId));
            return Results.Ok();
        });
    }
}
