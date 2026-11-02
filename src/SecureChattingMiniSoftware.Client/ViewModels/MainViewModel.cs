using CommunityToolkit.Mvvm.ComponentModel;
using SecureChattingMiniSoftware.Models;

namespace SecureChattingMiniSoftware.ViewModels;

/// <summary>
/// 应用级壳：持有认证页与聊天页两个子 VM，只负责“登录成功后切页 + 把会话交给聊天页”。
/// 业务逻辑分别住在 <see cref="AuthViewModel"/> 和 <see cref="ChatViewModel"/> 里。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isAuthenticated;

    public MainViewModel(AuthViewModel auth, ChatViewModel chat)
    {
        Auth = auth;
        Chat = chat;
        Auth.Authenticated += OnAuthenticated;
    }

    public AuthViewModel Auth { get; }

    public ChatViewModel Chat { get; }

    private async void OnAuthenticated(Session session)
    {
        try
        {
            await Chat.EnterAsync(session);
            IsAuthenticated = true;
        }
        catch (Exception ex)
        {
            Auth.Status = $"进入聊天页面失败：{ex.Message}";
        }
    }
}
