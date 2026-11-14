using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SecureChattingMiniSoftware.Models;
using SecureChattingMiniSoftware.ViewModels;

namespace SecureChattingMiniSoftware.Views;

public partial class ChatView : UserControl
{
    private const double SidebarWidth = 320;
    private const double CompactSidebarWidth = 244;

    /// <summary>窗口比这个值窄时切到紧凑布局（侧栏收窄、次要说明隐藏）。</summary>
    private const double CompactWidthThreshold = 900;

    private ChatViewModel? _attachedViewModel;
    private INotifyCollectionChanged? _observedMessages;

    public ChatView()
    {
        InitializeComponent();

        // Enter 必须在“隧道阶段”拦下来：AcceptsReturn 的 TextBox 会在冒泡阶段自己插入换行并吃掉事件。
        MessageInput.AddHandler(KeyDownEvent, OnMessageInputKeyDown, RoutingStrategies.Tunnel);

        SizeChanged += (_, _) => ApplyDensity(Bounds.Width);
        DataContextChanged += (_, _) => AttachToViewModel();
    }

    /// <summary>消息集合换了（切联系人 / 恢复历史）或追加了新消息时，把视图滚到底部。</summary>
    private void AttachToViewModel()
    {
        if (DataContext is not ChatViewModel viewModel || ReferenceEquals(viewModel, _attachedViewModel))
        {
            return;
        }

        if (_attachedViewModel is not null)
        {
            _attachedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _attachedViewModel = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ObserveMessages(viewModel.Messages);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatViewModel.Messages) && _attachedViewModel is not null)
        {
            ObserveMessages(_attachedViewModel.Messages);
        }
    }

    private void ObserveMessages(ObservableCollection<ChatMessageItem> messages)
    {
        if (_observedMessages is not null)
        {
            _observedMessages.CollectionChanged -= OnMessagesChanged;
        }

        _observedMessages = messages;
        _observedMessages.CollectionChanged += OnMessagesChanged;
        ScrollToEnd();
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScrollToEnd();

    /// <summary>
    /// 输入框的键盘约定：Enter 发送，Shift+Enter 换行。
    /// 属于纯 UI 行为（键盘手势），所以放在 code-behind；真正的发送逻辑仍在 ViewModel 的命令里。
    /// </summary>
    private void OnMessageInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            // Shift+Enter 交给 TextBox 自己插入换行
            return;
        }

        if (DataContext is ChatViewModel viewModel && viewModel.SendCommand.CanExecute(null))
        {
            viewModel.SendCommand.Execute(null);
        }

        // 不管能不能发出去，都不让 Enter 在这里插一个换行
        e.Handled = true;
    }

    /// <summary>
    /// 等一轮布局完成再滚：新气泡这时才真正进入可视区，立刻 ScrollToEnd 会滚不到位。
    /// </summary>
    private void ScrollToEnd()
        => Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd(), DispatcherPriority.Background);

    /// <summary>
    /// 把“我的唯一 ID”写进剪贴板。剪贴板挂在 TopLevel 上、属于视图层能力，
    /// 所以放在 code-behind；复制成功后的那句提示仍交给 ViewModel 决定。
    /// </summary>
    private async void OnCopyUserIdClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ChatViewModel viewModel || string.IsNullOrWhiteSpace(viewModel.UserId))
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(viewModel.UserId);
            viewModel.NotifyUserIdCopied();
        }
        catch (Exception)
        {
            // 剪贴板被别的程序占用时不该影响聊天，静默失败即可（用户可以手选中复制）。
        }
    }

    private void ApplyDensity(double width)
    {
        var compact = width > 0 && width < CompactWidthThreshold;
        Sidebar.Width = compact ? CompactSidebarWidth : SidebarWidth;
        AddFriendHint.IsVisible = !compact;
    }
}
