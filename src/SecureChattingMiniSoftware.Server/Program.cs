using SecureChattingMiniSoftware.Server;

// 组合根：只负责注册依赖、挂中间件、映射路由。业务代码都在各自的文件里。

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<UserStore>();
builder.Services.AddSingleton<FriendStore>();
builder.Services.AddSingleton<FriendRequestStore>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<FriendshipNotifier>();
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddSingleton<MessageStore>();
builder.Services.AddSingleton<MessageRateLimiter>();
builder.Services.AddSignalR();
builder.Services.AddAuthRateLimiting();

var app = builder.Build();

// 出错只回一句通用文案，别把堆栈和内部细节丢给客户端。
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new ApiError("服务器内部错误。"));
}));

app.UseRateLimiter();
app.MapUserEndpoints();
app.MapHub<ChatHub>("/chatHub");

app.Run();
