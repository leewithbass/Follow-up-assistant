using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatBrowser.App.Application;
using FloatBrowser.App.Config;
using FloatBrowser.App.Domain;

namespace FloatBrowser.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IBrowserService _browserService;
    private readonly IBookmarkService _bookmarkService;
    private readonly AppConfiguration _config;
    private CancellationTokenSource? _transientStatusCts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayAddressText), nameof(IsBookmarksHome))]
    private string addressText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string statusMessage = string.Empty;

    [ObservableProperty] private bool isStatusError;
    [ObservableProperty] private bool canGoBack;
    [ObservableProperty] private bool canGoForward;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private bool isTopmost;
    [ObservableProperty] private bool isBorderless;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpacity100), nameof(IsOpacity90), nameof(IsOpacity80), nameof(IsOpacity70))]
    private double opacityValue;

    public ObservableCollection<BookmarkItem> Bookmarks { get; } = [];

    public bool IsBookmarksHome =>
        string.Equals(AddressText?.Trim(), AppDefaults.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase);

    public string DisplayAddressText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(AddressText))
            {
                return "输入网址或打开书签...";
            }

            return IsBookmarksHome ? "书签主页 · app://bookmarks" : AddressText;
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool IsOpacity100 => OpacityValue >= 0.95;
    public bool IsOpacity90 => Math.Abs(OpacityValue - 0.9) < 0.01;
    public bool IsOpacity80 => Math.Abs(OpacityValue - 0.8) < 0.01;
    public bool IsOpacity70 => OpacityValue <= 0.71;

    public MainWindowViewModel(IBrowserService browserService, IBookmarkService bookmarkService, AppConfiguration config)
    {
        _browserService = browserService;
        _bookmarkService = bookmarkService;
        _config = config;
        IsTopmost = config.Window.Topmost;
        IsBorderless = config.Window.Borderless;
        OpacityValue = config.Window.Opacity;
        _browserService.BrowserStateChanged += (_, _) => RefreshBrowserState();
    }

    public async Task InitializeAsync()
    {
        AddressText = _config.Browser.HomeUrl;
        await HomeAsync();
        await LoadBookmarksAsync();
    }

    [RelayCommand]
    public async Task OpenAsync()
    {
        if (string.Equals(AddressText?.Trim(), AppDefaults.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
        {
            await _browserService.GoHomeAsync();
            AddressText = AppDefaults.DefaultHomeUrl;
            ClearStatus();
            return;
        }

        var url = NormalizeUrl(AddressText ?? string.Empty);
        if (url is null)
        {
            SetStatus("不是有效的网址", isError: true);
            return;
        }

        if (!await _browserService.NavigateAsync(url))
        {
            SetStatus("页面加载失败", isError: true);
            return;
        }

        AddressText = url;
        SetStatus("加载中...", isError: false);
    }

    [RelayCommand] public Task BackAsync() => _browserService.GoBackAsync();
    [RelayCommand] public Task ForwardAsync() => _browserService.GoForwardAsync();
    [RelayCommand] public Task RefreshAsync() => _browserService.RefreshAsync();
    [RelayCommand] public Task StopAsync() => _browserService.StopAsync();
    [RelayCommand] public Task RefreshOrStopAsync() => IsLoading ? StopAsync() : RefreshAsync();

    [RelayCommand]
    public async Task HomeAsync()
    {
        await _browserService.GoHomeAsync();
        AddressText = _config.Browser.HomeUrl;
        ClearStatus();
    }

    [RelayCommand]
    public async Task AddBookmarkAsync()
    {
        var item = new BookmarkItem
        {
            Title = await _browserService.GetCurrentTitleAsync(),
            Url = await _browserService.GetCurrentUrlAsync(),
            CreatedAt = DateTime.UtcNow
        };
        await _bookmarkService.AddAsync(item);
        await LoadBookmarksAsync();
        if (IsBookmarksHome)
        {
            await _browserService.GoHomeAsync();
        }
        else
        {
            ShowTransientStatus("已添加书签");
        }
    }

    public async Task LoadBookmarksAsync()
    {
        Bookmarks.Clear();
        foreach (var item in await _bookmarkService.GetAllAsync())
        {
            Bookmarks.Add(item);
        }
    }

    public static string? NormalizeUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var value = raw.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
        {
            return u.ToString();
        }

        if (Regex.IsMatch(value, "^[a-zA-Z0-9.-]+\\.[a-zA-Z]{2,}$"))
        {
            var https = $"https://{value}";
            if (Uri.TryCreate(https, UriKind.Absolute, out _)) return https;
        }

        return null;
    }

    private void SetStatus(string message, bool isError)
    {
        _transientStatusCts?.Cancel();
        IsStatusError = isError;
        StatusMessage = message;
    }

    private void ClearStatus()
    {
        _transientStatusCts?.Cancel();
        IsStatusError = false;
        StatusMessage = string.Empty;
    }

    private async void ShowTransientStatus(string message)
    {
        _transientStatusCts?.Cancel();
        var cts = new CancellationTokenSource();
        _transientStatusCts = cts;
        IsStatusError = false;
        StatusMessage = message;

        try
        {
            await Task.Delay(2200, cts.Token);
            if (!cts.IsCancellationRequested && string.Equals(StatusMessage, message, StringComparison.Ordinal))
            {
                StatusMessage = string.Empty;
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    private async void RefreshBrowserState()
    {
        try
        {
            CanGoBack = _browserService.CanGoBack;
            CanGoForward = _browserService.CanGoForward;
            IsLoading = _browserService.IsLoading;
            if (IsLoading)
            {
                SetStatus("加载中...", isError: false);
            }
            else
            {
                AddressText = await _browserService.GetCurrentUrlAsync();
                if (string.Equals(StatusMessage, "加载中...", StringComparison.Ordinal))
                {
                    ClearStatus();
                }
            }
        }
        catch
        {
            // Ignore transient shutdown/navigation errors while refreshing UI state.
        }
    }
}
