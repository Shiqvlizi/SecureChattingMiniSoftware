using CommunityToolkit.Mvvm.ComponentModel;
using SecureChattingMiniSoftware.Models;
using SecureChattingMiniSoftware.Services;

namespace SecureChattingMiniSoftware.ViewModels;

/// <summary>
/// 应用级壳：持有认证页与聊天页两个子 VM，只负责“登录成功后切页、退出登录后回切页并清本机密钥”。
/// 业务逻辑分别住在 <see cref="AuthViewModel"/> 和 <see cref="ChatViewModel"/> 里。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly ChatHistoryStore _history;
    private readonly CryptoService _crypto;

    [ObservableProperty]
    private bool _isAuthenticated;

    public MainViewModel(
        AuthViewModel auth,
        ChatViewModel chat,
        ChatHistoryStore history,
        CryptoService crypto)
    {
        Auth = auth;
        Chat = chat;
        _history = history;
        _crypto = crypto;

        Auth.Authenticated += OnAuthenticated;
        Chat.LoggedOut += OnLoggedOut;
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

    /// <summary>退出登录：聊天页已经自己清理过了，这里负责把本机密钥收起来并切回认证页。</summary>
    private void OnLoggedOut(string lastUserId)
    {
        _history.Lock();
        _crypto.Lock();
        Auth.ResetForLogout(lastUserId);
        IsAuthenticated = false;
    }
}
