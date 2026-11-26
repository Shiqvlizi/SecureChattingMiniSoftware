using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SecureChattingMiniSoftware.ViewModels;

namespace SecureChattingMiniSoftware.Views;

public partial class MainWindow : Window
{
    // 设计器需要无参构造，运行时走下面这个带 ViewModel 的构造（由 DI 解析）。
    public MainWindow()
    {
        InitializeComponent();

        // 点到空白处就把焦点还掉：否则输入框失焦不明显，光标一直在闪。
        // 用隧道阶段监听，保证在处理前就判断好“这次点击是不是落在一个可聚焦控件上”。
        AddHandler(PointerPressedEvent, OnPointerPressedClearFocus, RoutingStrategies.Tunnel);

        // PointerPressedEvent += OnPointerPressedClearFocus 并且为 Tunnel
    }

    public MainWindow(MainViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    /// <summary>
    /// 点空白区域 => 清除焦点（和常见桌面软件的行为一致）。
    /// 点在输入框、下拉框、按钮、列表项这些可聚焦控件（或它们的子元素）上时保持原样。
    /// </summary>
    private void OnPointerPressedClearFocus(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (HasFocusableAncestor(e.Source as Visual))
        {
            return;
        }

        // Avalonia 12 的 IFocusManager 没有 ClearFocus，标准做法是把焦点交给一个不可见但可聚焦的元素
        FocusSink.Focus();
    }

    /// <summary>
    /// 从被点的元素往上找，看落在不落在可聚焦控件里。
    /// 找到顶部（本窗口）就停：窗口自己也是可聚焦的，继续往上会永远返回 true。
    /// </summary>
    private static bool HasFocusableAncestor(Visual? source)
    {
        for (var current = source; current is not null && current is not TopLevel; current = current.GetVisualParent())
        {
            if (current is InputElement { Focusable: true })
            {
                return true;
            }
        }

        return false;
    }

    private void OnThemeToggleClick(object? sender, RoutedEventArgs e)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        var switchToDark = app.ActualThemeVariant != ThemeVariant.Dark;
        app.RequestedThemeVariant = switchToDark ? ThemeVariant.Dark : ThemeVariant.Light;
    }
}
