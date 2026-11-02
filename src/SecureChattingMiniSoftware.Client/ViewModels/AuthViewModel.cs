using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureChattingMiniSoftware.Models;
using SecureChattingMiniSoftware.Services;

namespace SecureChattingMiniSoftware.ViewModels;

public enum AuthMode
{
    Login,
    Register
}

/// <summary>
/// 认证页 ViewModel：服务器地址、登录/注册切换、注册与登录两个命令。
/// 登录成功后抛出 <see cref="Authenticated"/>，由 MainViewModel 接住并切到聊天页。
/// </summary>
public partial class AuthViewModel : ObservableObject
{
    private readonly ServerApi _api;

    [ObservableProperty]
    private string _serverHost = "127.0.0.1";

    [ObservableProperty]
    private int _serverPort = 5080;

    [ObservableProperty]
    private string _nickname = $"用户{Random.Shared.Next(1000, 9999)}";

    [ObservableProperty]
    private string _userId = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _status = "请选择登录或注册。";

    [ObservableProperty]
    private AuthMode _mode = AuthMode.Login;

    public AuthViewModel(ServerApi api) => _api = api;

    public event Action<Session>? Authenticated;

    public bool IsLoginMode => Mode == AuthMode.Login;

    public bool IsRegisterMode => Mode == AuthMode.Register;

    partial void OnModeChanged(AuthMode value)
    {
        OnPropertyChanged(nameof(IsLoginMode));
        OnPropertyChanged(nameof(IsRegisterMode));
        Status = value == AuthMode.Login ? "请输入唯一 ID 和密码登录。" : "请输入昵称和密码注册。";
    }

    [RelayCommand]
    private void ShowLogin() => Mode = AuthMode.Login;

    [RelayCommand]
    private void ShowRegister() => Mode = AuthMode.Register;

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (!Validate(requireUserId: false))
        {
            return;
        }

        Status = "正在注册…";
        var result = await _api.RegisterAsync(ServerHost.Trim(), ServerPort, Nickname.Trim(), Password);
        if (!result.IsSuccess || result.Value is null)
        {
            Status = $"注册失败：{result.Error}";
            return;
        }

        UserId = result.Value.UserId;
        Mode = AuthMode.Login;
        Status = $"注册成功，唯一 ID：{UserId}。请保存它并登录。";
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (!Validate(requireUserId: true))
        {
            return;
        }

        Status = "正在登录…";
        var result = await _api.LoginAsync(ServerHost.Trim(), ServerPort, UserId.Trim(), Password);
        if (!result.IsSuccess || result.Value is null)
        {
            Status = result.StatusCode == 401
                ? "登录失败：唯一 ID 或密码不正确。"
                : $"登录失败：{result.Error}";
            return;
        }

        var login = result.Value;
        Password = string.Empty;
        Status = $"登录成功：{login.Nickname}";
        Authenticated?.Invoke(new Session(
            UserId: login.UserId,
            Nickname: string.IsNullOrWhiteSpace(login.Nickname) ? login.UserId : login.Nickname,
            Token: login.SessionToken,
            ServerHost: ServerHost.Trim(),
            ServerPort: ServerPort));
    }

    private bool Validate(bool requireUserId)
    {
        if (string.IsNullOrWhiteSpace(ServerHost))
        {
            Status = "请输入服务器地址。";
            return false;
        }

        if (ServerPort is < 1 or > 65535)
        {
            Status = "端口范围应为 1-65535。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Password) || Password.Length < 6)
        {
            Status = "用户密码至少需要 6 位。";
            return false;
        }

        if (requireUserId && string.IsNullOrWhiteSpace(UserId))
        {
            Status = "请输入你的唯一 ID。";
            return false;
        }

        if (!requireUserId && string.IsNullOrWhiteSpace(Nickname))
        {
            Status = "请输入昵称。";
            return false;
        }

        return true;
    }
}
