using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SecureChattingMiniSoftware.ViewModel;

namespace SecureChattingMiniSoftware
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private bool _isDarkTheme = true;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = new MainViewModel();
        }

        private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
        {
            _isDarkTheme = !_isDarkTheme;
            ApplyTheme(_isDarkTheme);
        }

        private void ApplyTheme(bool isDarkTheme)
        {
            if (isDarkTheme)
            {
                SetBrush("WindowBackgroundBrush", 0x0B, 0x12, 0x20);
                SetBrush("SurfaceBrush", 0x11, 0x18, 0x27);
                SetBrush("SurfaceAltBrush", 0x17, 0x20, 0x33);
                SetBrush("SidebarBrush", 0x0F, 0x17, 0x2A);
                SetBrush("ChatBackgroundBrush", 0x0B, 0x12, 0x20);
                SetBrush("BorderLineBrush", 0x26, 0x32, 0x44);
                SetBrush("TextBrush", 0xE5, 0xE7, 0xEB);
                SetBrush("SubTextBrush", 0x94, 0xA3, 0xB8);
                SetBrush("InputBrush", 0x0B, 0x12, 0x20);
                SetBrush("InputBorderBrush", 0x33, 0x41, 0x55);
                SetBrush("AuthStatusBrush", 0x5E, 0xEA, 0xD4);
                SetBrush("BubbleBrush", 0x17, 0x20, 0x33);
                SetBrush("MyBubbleBrush", 0x14, 0x53, 0x2D);
                SetBrush("SystemBubbleBrush", 0x1E, 0x29, 0x3B);
                ThemeToggleButton.Content = "☀";
                return;
            }

            SetBrush("WindowBackgroundBrush", 0xEA, 0xF0, 0xF8);
            SetBrush("SurfaceBrush", 0xFF, 0xFF, 0xFF);
            SetBrush("SurfaceAltBrush", 0xF6, 0xFA, 0xFF);
            SetBrush("SidebarBrush", 0xF4, 0xF8, 0xFF);
            SetBrush("ChatBackgroundBrush", 0xEE, 0xF4, 0xFC);
            SetBrush("BorderLineBrush", 0xE4, 0xEC, 0xF6);
            SetBrush("TextBrush", 0x11, 0x18, 0x27);
            SetBrush("SubTextBrush", 0x6B, 0x72, 0x80);
            SetBrush("InputBrush", 0xFF, 0xFF, 0xFF);
            SetBrush("InputBorderBrush", 0xD6, 0xDF, 0xEA);
            SetBrush("AuthStatusBrush", 0x0F, 0x76, 0x6E);
            SetBrush("BubbleBrush", 0xFF, 0xFF, 0xFF);
            SetBrush("MyBubbleBrush", 0xDD, 0xF7, 0xC8);
            SetBrush("SystemBubbleBrush", 0xE6, 0xED, 0xF7);
            ThemeToggleButton.Content = "🌙";
        }

        private void SetBrush(string key, byte red, byte green, byte blue)
        {
            Resources[key] = new SolidColorBrush(Color.FromRgb(red, green, blue));
        }

        private void RootPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject source)
            {
                return;
            }

            if (FindVisualParent<TextBoxBase>(source) is not null || FindVisualParent<PasswordBox>(source) is not null)
            {
                return;
            }

            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, this);
        }

        private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
        {
            while (child is not null)
            {
                if (child is T parent)
                {
                    return parent;
                }

                child = VisualTreeHelper.GetParent(child);
            }

            return null;
        }
    }
}