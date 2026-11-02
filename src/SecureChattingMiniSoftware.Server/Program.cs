using SecureChattingMiniSoftware.Server;

// 组合根：只负责注册依赖、挂中间件、映射路由。业务代码都在各自的文件里。

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<UserStore>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSignalR();
builder.Services.AddAuthRateLimiting();

var app = builder.Build();

app.UseRateLimiter();
app.MapUserEndpoints();
app.MapHub<ChatHub>("/chatHub");

app.Run();
