using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SecureChattingMiniSoftware.ViewModels;

/// <summary>
/// 应用级 ViewModel。骨架阶段只验证 DI + 绑定链路，认证、联系人、聊天等功能后续在这里长出来。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private string _statusText = "Avalonia 骨架已启动：依赖注入 + CommunityToolkit.Mvvm 就绪";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private int _clickCount;

    public string ButtonText => ClickCount == 0 ? "点我验证绑定" : $"绑定正常（第 {ClickCount} 次）";

    [RelayCommand]
    private void Ping() => ClickCount++;
}
