using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SecureChattingMiniSoftware.Services;
using SecureChattingMiniSoftware.ViewModels;
using SecureChattingMiniSoftware.Views;

namespace SecureChattingMiniSoftware;

public partial class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _services = ConfigureServices();
            desktop.MainWindow = _services.GetRequiredService<MainWindow>();
            desktop.Exit += async (_, _) => await DisposeServicesAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    // 组合根：只有这里允许出现具体类型和 new。Service / Context / Manager 都在这里注册。
    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
        services.AddSingleton<IdentityStore>();
        services.AddSingleton<CryptoService>();
        services.AddSingleton<ChatHistoryStore>();
        services.AddSingleton<ConversationStore>();
        services.AddSingleton<ServerApi>();
        services.AddSingleton<ChatConnection>();

        services.AddSingleton<AuthViewModel>();
        services.AddSingleton<FriendRequestsViewModel>();
        services.AddSingleton<ChatViewModel>();
        services.AddSingleton<MainViewModel>();

        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    private async Task DisposeServicesAsync()
    {
        if (_services is null)
        {
            return;
        }

        await _services.DisposeAsync();
        _services = null;
    }
}
