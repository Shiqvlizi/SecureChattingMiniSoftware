using Avalonia.Controls;

namespace SecureChattingMiniSoftware.Views;

public partial class ChatView : UserControl
{
    private const double SidebarWidth = 320;
    private const double CompactSidebarWidth = 244;

    /// <summary>窗口比这个值窄时切到紧凑布局（侧栏收窄、次要说明隐藏）。</summary>
    private const double CompactWidthThreshold = 900;

    public ChatView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyDensity(Bounds.Width);
    }

    private void ApplyDensity(double width)
    {
        var compact = width > 0 && width < CompactWidthThreshold;
        Sidebar.Width = compact ? CompactSidebarWidth : SidebarWidth;
        AddFriendHint.IsVisible = !compact;
    }
}
