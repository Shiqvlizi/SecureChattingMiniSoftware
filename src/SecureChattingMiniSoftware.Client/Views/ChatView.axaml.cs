using Avalonia.Controls;

namespace SecureChattingMiniSoftware.Views;

public partial class ChatView : UserControl
{
    /// <summary>窗口比这个值窄时切到紧凑布局（侧栏收窄、次要说明隐藏）。</summary>
    private const double CompactWidthThreshold = 860;

    public ChatView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Classes.Set("compact", Bounds.Width < CompactWidthThreshold);
    }
}
