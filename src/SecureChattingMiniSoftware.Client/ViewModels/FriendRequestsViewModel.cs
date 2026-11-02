using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureChattingMiniSoftware.Models;
using SecureChattingMiniSoftware.Services;

namespace SecureChattingMiniSoftware.ViewModels;

/// <summary>
/// 好友申请：收到的申请列表 + 同意 / 拒绝 / 刷新。
/// 从 <see cref="ChatViewModel"/> 抽出来的理由：它和“发消息”没有任何关系，只是共用了侧栏；
/// 抽出去之后 ChatViewModel 不用再同时管两套列表。
/// 同意成功后只抛事件，联系人列表由 ChatViewModel 负责（它才是联系人列表的拥有者）。
/// </summary>
public partial class FriendRequestsViewModel : ObservableObject
{
    private readonly ServerApi _api;
    private Session? _session;

    [ObservableProperty]
    private ObservableCollection<FriendRequestItem> _items = new();

    [ObservableProperty]
    private bool _hasItems;

    public FriendRequestsViewModel(ServerApi api) => _api = api;

    /// <summary>同意之后抛出新好友资料，由持有联系人列表的一方接手。</summary>
    public event Action<UserProfileResponse>? FriendAccepted;

    /// <summary>给用户看的一句话状态，由外层统一展示，避免界面上出现两条状态行。</summary>
    public event Action<string>? StatusReported;

    public async Task LoadAsync(Session session)
    {
        _session = session;
        var result = await _api.GetFriendRequestsAsync(session.BaseUrl, session.UserId, session.Token);
        if (!result.IsSuccess || result.Value is null)
        {
            StatusReported?.Invoke($"好友申请加载失败：{result.Error}");
            return;
        }

        Items.Clear();
        foreach (var request in result.Value)
        {
            Items.Add(FriendRequestItem.FromIncoming(request));
        }

        HasItems = Items.Count > 0;
    }

    public void Reset()
    {
        Items.Clear();
        HasItems = false;
        _session = null;
    }

    [RelayCommand]
    private async Task AcceptAsync(FriendRequestItem? request)
    {
        if (_session is null || request is null)
        {
            return;
        }

        var result = await _api.AcceptFriendRequestAsync(_session.BaseUrl, _session.UserId, _session.Token, request.UserId);
        if (!result.IsSuccess || result.Value is null)
        {
            StatusReported?.Invoke($"同意失败：{result.Error}");
            return;
        }

        Remove(request);
        StatusReported?.Invoke($"已添加好友：{result.Value.Nickname}");
        FriendAccepted?.Invoke(result.Value);
    }

    [RelayCommand]
    private async Task RejectAsync(FriendRequestItem? request)
    {
        if (_session is null || request is null)
        {
            return;
        }

        var error = await _api.RejectFriendRequestAsync(_session.BaseUrl, _session.UserId, _session.Token, request.UserId);
        if (error is not null)
        {
            StatusReported?.Invoke($"拒绝失败：{error}");
            return;
        }

        Remove(request);
        StatusReported?.Invoke($"已拒绝 {request.Name} 的好友申请。");
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_session is not null)
        {
            await LoadAsync(_session);
        }
    }

    private void Remove(FriendRequestItem request)
    {
        Items.Remove(request);
        HasItems = Items.Count > 0;
    }
}
