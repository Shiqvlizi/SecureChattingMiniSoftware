using Avalonia;

namespace SecureChattingMiniSoftware;

internal static class Program
{
    // Avalonia 的入口点。BuildAvaloniaApp() 同时被可视化设计器使用，不要改成私有。
    [STAThread]
    public static void Main(string[] args)
        => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
