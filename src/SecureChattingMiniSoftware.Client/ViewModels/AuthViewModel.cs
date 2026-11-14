using System.Collections.ObjectModel;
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
/// 认证页 ViewModel：服务器地址/协议、登录注册切换、注册与登录两个命令。
/// 登录成功后解锁本地加密记录，并把 <see cref="Session"/> 交给 MainViewModel 切页。
/// </summary>
public partial class AuthViewModel : ObservableObject
{
    private static readonly string[] SupportedSchemes = ["http", "https"];

    private readonly ServerApi _api;
    private readonly ChatHistoryStore _history;
    private readonly CryptoService _crypto;

    [ObservableProperty]
    private string _serverScheme = "http";

    [ObservableProperty]
    private string _serverHost = "127.0.0.1";

    /// <summary>
    /// 端口用字符串接收，提交时再解析成 int。
    /// 如果直接绑 int，用户把框清空或输入非数字时，绑定层会抛 InvalidCastException 并把异常显示在界面上。
    /// </summary>
    [ObservableProperty]
    private string _serverPort = "5080";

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

    /// <summary>“忘了 ID”面板是否展开。</summary>
    [ObservableProperty]
    private bool _isLookupVisible;

    [ObservableProperty]
    private string _lookupNickname = string.Empty;

    [ObservableProperty]
    private string _lookupStatus = string.Empty;

    /// <summary>按昵称查到的候选账号。</summary>
    public ObservableCollection<FoundAccount> LookupResults { get; } = new();

    public AuthViewModel(ServerApi api, ChatHistoryStore history, CryptoService crypto)
    {
        _api = api;
        _history = history;
        _crypto = crypto;
    }

    public event Action<Session>? Authenticated;

    public IReadOnlyList<string> ServerSchemes => SupportedSchemes;

    public bool IsLoginMode => Mode == AuthMode.Login;

    public bool IsRegisterMode => Mode == AuthMode.Register;

    /// <summary>登录/注册共用的那一行提示。放在共用区且高度固定，所以切换 tab 时卡片不会变高变矮。</summary>
    public string ModeHint => Mode == AuthMode.Register
        ? "昵称可重复，唯一 ID 由服务端生成；忘了可以用昵称找回。"
        : "唯一 ID 是注册时由服务端生成的 10 位数字。";

    private string BaseUrl => $"{NormalizeScheme(ServerScheme)}://{ServerHost.Trim()}:{Port}";

    /// <summary>解析后的端口；框里还没填好时先按默认 5080 算，真正校验在 <see cref="Validate"/> 里做。</summary>
    private int Port => int.TryParse(ServerPort.Trim(), out var port) ? port : DefaultPort;

    private const int DefaultPort = 5080;

    partial void OnModeChanged(AuthMode value)
    {
        OnPropertyChanged(nameof(IsLoginMode));
        OnPropertyChanged(nameof(IsRegisterMode));
        OnPropertyChanged(nameof(ModeHint));
        Status = value == AuthMode.Login ? "请输入唯一 ID 和密码登录。" : "请输入昵称和密码注册。";
    }

    [RelayCommand]
    private void ShowLogin() => Mode = AuthMode.Login;

    [RelayCommand]
    private void ShowRegister() => Mode = AuthMode.Register;

    /// <summary>展开/收起“忘了 ID”面板。</summary>
    [RelayCommand]
    private void ToggleLookup()
    {
        IsLookupVisible = !IsLookupVisible;
        LookupStatus = IsLookupVisible ? "输入注册时用的昵称，点查找。" : string.Empty;
    }

    /// <summary>按昵称查唯一 ID（昵称不唯一，所以可能查到多个）。</summary>
    [RelayCommand]
    private async Task FindIdAsync()
    {
        var nickname = LookupNickname.Trim();
        if (nickname.Length == 0)
        {
            LookupStatus = "请先输入昵称。";
            return;
        }

        LookupStatus = "正在查找…";
        LookupResults.Clear();

        var result = await _api.LookupByNicknameAsync(BaseUrl, nickname);
        if (!result.IsSuccess || result.Value is null)
        {
            LookupStatus = $"查找失败：{result.Error}";
            return;
        }

        foreach (var account in result.Value)
        {
            LookupResults.Add(new FoundAccount(account.UserId, account.Nickname, account.CreatedAt));
        }

        LookupStatus = LookupResults.Count == 0
            ? $"没有找到昵称为「{nickname}」的账号。"
            : $"找到 {LookupResults.Count} 个账号，点一条把 ID 填进上面的登录框。";
    }

    /// <summary>点一条查找结果，把 ID 填进登录框。</summary>
    [RelayCommand]
    private void UseFoundId(FoundAccount? account)
    {
        if (account is null)
        {
            return;
        }

        UserId = account.UserId;
        Mode = AuthMode.Login;
        LookupStatus = $"已填入 {account.Nickname} 的 ID，输入密码即可登录。";
    }

    /// <summary>退出登录后回到认证页：清掉密码与查找结果，保留服务器地址和刚才的 ID 方便再登录。</summary>
    public void ResetForLogout(string? lastUserId)
    {
        Password = string.Empty;
        LookupNickname = string.Empty;
        LookupResults.Clear();
        LookupStatus = string.Empty;
        IsLookupVisible = false;
        Mode = AuthMode.Login;
        UserId = lastUserId ?? string.Empty;
        Status = "已退出登录。";
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (!Validate(requireUserId: false))
        {
            return;
        }

        Status = "正在注册…";
        var result = await _api.RegisterAsync(BaseUrl, Nickname.Trim(), Password);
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
        var result = await _api.LoginAsync(BaseUrl, UserId.Trim(), Password);
        if (!result.IsSuccess || result.Value is null)
        {
            Status = result.StatusCode == 401
                ? "登录失败：唯一 ID 或密码不正确。"
                : $"登录失败：{result.Error}";
            return;
        }

        var login = result.Value;

        // 本地记录和本机身份（RSA 私钥）都用登录密码派生的密钥保护，所以要赶在清空密码之前解锁。
        var historyUnlocked = _history.TryUnlock(login.UserId, Password);
        var identityUnlocked = _crypto.TryUnlock(login.UserId, Password);
        Password = string.Empty;

        var nickname = string.IsNullOrWhiteSpace(login.Nickname) ? login.UserId : login.Nickname;
        Status = (historyUnlocked, identityUnlocked) switch
        {
            (true, true) => $"登录成功：{nickname}",
            (false, true) => $"登录成功：{nickname}（本地记录无法加密保存，本次不落盘）",
            (true, false) => $"登录成功：{nickname}（本机身份文件解不开，本次只能收新消息，离线消息和旧记录解不开）",
            (false, false) => $"登录成功：{nickname}（本机存储不可用，记录不落盘、离线消息解不开）",
        };

        Authenticated?.Invoke(new Session(
            UserId: login.UserId,
            Nickname: nickname,
            Token: login.SessionToken,
            ServerScheme: NormalizeScheme(ServerScheme),
            ServerHost: ServerHost.Trim(),
            ServerPort: Port));
    }

    private static string NormalizeScheme(string? scheme)
        => scheme is not null && scheme.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";

    private bool Validate(bool requireUserId)
    {
        if (string.IsNullOrWhiteSpace(ServerHost))
        {
            Status = "请输入服务器地址。";
            return false;
        }

        if (!int.TryParse(ServerPort.Trim(), out var port) || port is < 1 or > 65535)
        {
            Status = "端口要填 1-65535 之间的数字（默认 5080）。";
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
