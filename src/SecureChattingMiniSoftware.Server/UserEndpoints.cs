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

        // 按昵称找回唯一 ID：登录页在没登录时用，所以不带 Bearer，靠按 IP 限流挡住批量枚举。
        app.MapGet("/api/users/lookup-by-nickname", (string? nickname, UserStore users) =>
        {
            var results = users.FindByNickname(nickname ?? string.Empty)
                .Select(user => new UserLookupResult(user.UserId, user.Nickname, user.CreatedAt))
                .ToArray();

            return Results.Ok(results);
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

        // 发送好友申请。对方此前也申请过你 → 直接互相成为好友（避免两边都挂着待处理）。
        app.MapPost("/api/users/friend-requests", async (SendFriendRequestRequest request, HttpContext http, UserStore users, FriendStore friends, FriendRequestStore requests, FriendshipNotifier notifier, SessionStore sessions) =>
        {
            var requesterUserId = UserIds.Normalize(request.RequesterUserId);
            var targetUserId = UserIds.Normalize(request.TargetUserId);

            if (!sessions.IsValid(requesterUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            if (requesterUserId == targetUserId)
            {
                return Results.BadRequest(new ApiError("不能添加自己。"));
            }

            var targetProfile = users.GetProfile(targetUserId);
            if (targetProfile is null)
            {
                return Results.NotFound();
            }

            if (friends.GetFriendIds(requesterUserId).Contains(targetUserId))
            {
                return Results.BadRequest(new ApiError("你们已经是好友了。"));
            }

            if (requests.Exists(targetUserId, requesterUserId))
            {
                await requests.RemoveAsync(targetUserId, requesterUserId);
                await friends.AddAsync(requesterUserId, targetUserId);
                await friends.AddAsync(targetUserId, requesterUserId);

                // 双向都受影响：一边多了一个好友，另一边少了待处理申请
                await notifier.NotifyAsync(requesterUserId);
                await notifier.NotifyAsync(targetUserId);

                return Results.Ok(new FriendRequestResult("accepted", targetProfile));
            }

            await requests.AddAsync(requesterUserId, targetUserId);
            await notifier.NotifyAsync(targetUserId);
            return Results.Ok(new FriendRequestResult("pending", targetProfile));
        });

        // 我收到的待处理好友申请
        app.MapGet("/api/users/{userId}/friend-requests", (string userId, HttpContext http, UserStore users, FriendRequestStore requests, SessionStore sessions) =>
        {
            var ownerUserId = UserIds.Normalize(userId);
            if (!sessions.IsValid(ownerUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var incoming = requests.GetIncoming(ownerUserId)
                .Select(request => users.GetProfile(request.RequesterUserId) is { } profile
                    ? new IncomingFriendRequest(profile.UserId, profile.Nickname, profile.PublicKey, request.CreatedAt)
                    : null)
                .Where(request => request is not null)
                .ToArray();

            return Results.Ok(incoming);
        });

        // 同意：双向建立好友关系，并清掉这条申请
        app.MapPost("/api/users/{userId}/friend-requests/{requesterUserId}/accept", async (string userId, string requesterUserId, HttpContext http, UserStore users, FriendStore friends, FriendRequestStore requests, FriendshipNotifier notifier, SessionStore sessions) =>
        {
            var ownerUserId = UserIds.Normalize(userId);
            var requester = UserIds.Normalize(requesterUserId);

            if (!sessions.IsValid(ownerUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            if (!requests.Exists(requester, ownerUserId))
            {
                return Results.NotFound(new ApiError("这条好友申请不存在或已被处理。"));
            }

            await friends.AddAsync(ownerUserId, requester);
            await friends.AddAsync(requester, ownerUserId);
            await requests.RemoveAsync(requester, ownerUserId);

            // 申请人那边要立刻看到新好友，不用自己点刷新
            await notifier.NotifyAsync(requester);

            return Results.Ok(users.GetProfile(requester));
        });

        // 拒绝：只清掉申请，不建立任何关系；但要告诉申请人被拒了，否则他那边一直停在“等对方同意”
        app.MapPost("/api/users/{userId}/friend-requests/{requesterUserId}/reject", async (string userId, string requesterUserId, HttpContext http, UserStore users, FriendRequestStore requests, FriendshipNotifier notifier, SessionStore sessions) =>
        {
            var ownerUserId = UserIds.Normalize(userId);
            var requester = UserIds.Normalize(requesterUserId);

            if (!sessions.IsValid(ownerUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var removed = await requests.RemoveAsync(requester, ownerUserId);
            if (removed)
            {
                var nickname = users.GetNickname(ownerUserId) ?? ownerUserId;
                await notifier.NotifyFriendRequestRejectedAsync(requester, ownerUserId, nickname);
            }

            return Results.Ok();
        });

        // 删除好友：双向删除（否则会出现“我删了他，他还挂着我”），幂等，删了不存在的也返回 200。
        app.MapDelete("/api/users/{userId}/friends/{friendUserId}", async (string userId, string friendUserId, HttpContext http, FriendStore friends, FriendshipNotifier notifier, SessionStore sessions) =>
        {
            var ownerUserId = UserIds.Normalize(userId);
            if (!sessions.IsValid(ownerUserId, TokenAccess.ReadToken(http) ?? string.Empty))
            {
                return Results.Unauthorized();
            }

            var friendId = UserIds.Normalize(friendUserId);
            await friends.RemoveAsync(ownerUserId, friendId);
            await friends.RemoveAsync(friendId, ownerUserId);

            // 对方的好友列表也得跟着变，通知他自己刷新
            await notifier.NotifyAsync(friendId);

            return Results.Ok();
        });
    }
}
