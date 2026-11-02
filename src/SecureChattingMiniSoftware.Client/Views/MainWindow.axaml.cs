using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using SecureChattingMiniSoftware.ViewModels;

namespace SecureChattingMiniSoftware.Views;

public partial class MainWindow : Window
{
    // 设计器需要无参构造，运行时走下面这个带 ViewModel 的构造（由 DI 解析）。
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    private void OnThemeToggleClick(object? sender, RoutedEventArgs e)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        var switchToDark = app.ActualThemeVariant != ThemeVariant.Dark;
        app.RequestedThemeVariant = switchToDark ? ThemeVariant.Dark : ThemeVariant.Light;
        ThemeToggleButton.Content = switchToDark ? "浅色" : "深色";
    }
}
