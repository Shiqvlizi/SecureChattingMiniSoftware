using Avalonia.Controls;
using SecureChattingMiniSoftware.ViewModels;

namespace SecureChattingMiniSoftware.Views;

public partial class MainWindow : Window
{
    // 设计器需要无参构造，运行时走下面这个带 ViewModel 的构造。
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }
}
