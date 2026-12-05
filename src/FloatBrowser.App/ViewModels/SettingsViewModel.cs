using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatBrowser.App.Application;
using FloatBrowser.App.Domain;

namespace FloatBrowser.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly AppConfiguration _config;

    [ObservableProperty] private string back = string.Empty;
    [ObservableProperty] private string forward = string.Empty;
    [ObservableProperty] private string refresh = string.Empty;
    [ObservableProperty] private string toggleVisibility = string.Empty;
    [ObservableProperty] private string home = string.Empty;
    [ObservableProperty] private string playPauseMedia = string.Empty;
    [ObservableProperty] private string homeUrl = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string message = string.Empty;

    [ObservableProperty] private bool isError;

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    public SettingsViewModel(ISettingsService settingsService, AppConfiguration config)
    {
        _settingsService = settingsService;
        _config = config;
        LoadFromConfig();
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        var hotkeys = new[] { Back, Forward, Refresh, ToggleVisibility, Home, PlayPauseMedia };
        if (hotkeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != hotkeys.Length)
        {
            IsError = true;
            Message = "快捷键存在重复，无法保存";
            return;
        }

        _config.Hotkeys.Back = Back.Trim();
        _config.Hotkeys.Forward = Forward.Trim();
        _config.Hotkeys.Refresh = Refresh.Trim();
        _config.Hotkeys.ToggleVisibility = ToggleVisibility.Trim();
        _config.Hotkeys.Home = Home.Trim();
        _config.Hotkeys.PlayPauseMedia = PlayPauseMedia.Trim();
        _config.Browser.HomeUrl = HomeUrl.Trim();

        await _settingsService.SaveAsync(_config);
        IsError = false;
        Message = "设置已保存";
    }

    [RelayCommand]
    public async Task RestoreDefaultsAsync()
    {
        var defaults = await _settingsService.RestoreDefaultsAsync();
        _config.Window = defaults.Window;
        _config.Browser = defaults.Browser;
        _config.Hotkeys = defaults.Hotkeys;
        LoadFromConfig();
        IsError = false;
        Message = "已恢复默认设置";
    }

    private void LoadFromConfig()
    {
        Back = _config.Hotkeys.Back;
        Forward = _config.Hotkeys.Forward;
        Refresh = _config.Hotkeys.Refresh;
        ToggleVisibility = _config.Hotkeys.ToggleVisibility;
        Home = _config.Hotkeys.Home;
        PlayPauseMedia = _config.Hotkeys.PlayPauseMedia;
        HomeUrl = _config.Browser.HomeUrl;
        IsError = false;
        Message = string.Empty;
    }
}
