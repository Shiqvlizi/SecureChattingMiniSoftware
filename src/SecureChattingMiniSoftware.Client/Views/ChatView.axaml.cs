using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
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
    /// 等一轮布局完成再滚：新气泡这时才真正进入可视区，立刻 ScrollToEnd 会滚不到位。
    /// </summary>
    private void ScrollToEnd()
        => Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd(), DispatcherPriority.Background);

    private void ApplyDensity(double width)
    {
        var compact = width > 0 && width < CompactWidthThreshold;
        Sidebar.Width = compact ? CompactSidebarWidth : SidebarWidth;
        AddFriendHint.IsVisible = !compact;
    }
}
