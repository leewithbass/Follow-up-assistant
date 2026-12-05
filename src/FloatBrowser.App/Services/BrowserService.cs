using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using FloatBrowser.App.Application;
using FloatBrowser.App.Config;
using FloatBrowser.App.Domain;
using FloatBrowser.App.Infrastructure;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FloatBrowser.App.Services;

public class BrowserService : IBrowserService
{
    private const string DisableBackgroundThrottlingArgs =
        "--disable-background-timer-throttling " +
        "--disable-renderer-backgrounding " +
        "--disable-backgrounding-occluded-windows";

    private readonly ILogger _logger;
    private readonly ISettingsService _settingsService;
    private readonly IBookmarkService _bookmarkService;
    private readonly AppConfiguration _config;
    private WebView2? _webView;
    private bool _isShowingBookmarksHome;

    public BrowserService(ILogger logger, ISettingsService settingsService, IBookmarkService bookmarkService, AppConfiguration config)
    {
        _logger = logger;
        _settingsService = settingsService;
        _bookmarkService = bookmarkService;
        _config = config;
    }

    public bool CanGoBack => _webView?.CoreWebView2?.CanGoBack ?? false;
    public bool CanGoForward => _webView?.CoreWebView2?.CanGoForward ?? false;
    public bool IsLoading { get; private set; }
    public event EventHandler? BrowserStateChanged;

    public async Task InitializeAsync(WebView2 webView)
    {
        _webView = webView;
        try
        {
            var envOptions = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = DisableBackgroundThrottlingArgs
            };
            var env = await CoreWebView2Environment.CreateAsync(
                userDataFolder: _settingsService.GetWebViewUserDataFolder(),
                options: envOptions);
            await _webView.EnsureCoreWebView2Async(env);
            await _logger.LogInfoAsync($"WebView2 initialized with browser args: {DisableBackgroundThrottlingArgs}");
            _webView.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                _webView.CoreWebView2.Navigate(e.Uri);
            };
            _webView.CoreWebView2.NavigationStarting += (_, args) =>
            {
                if (!string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    _isShowingBookmarksHome = false;
                }

                IsLoading = true;
                BrowserStateChanged?.Invoke(this, EventArgs.Empty);
            };
            _webView.CoreWebView2.NavigationCompleted += (_, _) => { IsLoading = false; BrowserStateChanged?.Invoke(this, EventArgs.Empty); };
            _webView.CoreWebView2.HistoryChanged += (_, _) => BrowserStateChanged?.Invoke(this, EventArgs.Empty);
            _webView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync("WebView2 initialize failed.", ex);
        }
    }

    public async Task<bool> NavigateAsync(string url)
    {
        if (_webView?.CoreWebView2 is null)
        {
            return false;
        }

        try
        {
            _isShowingBookmarksHome = false;
            _webView.CoreWebView2.Navigate(url);
            await Task.CompletedTask;
            return true;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync($"Navigate failed: {url}", ex);
            return false;
        }
    }

    public Task GoBackAsync()
    {
        _ = _logger.LogInfoAsync($"Browser GoBack requested: canGoBack={CanGoBack}, hasCore={_webView?.CoreWebView2 is not null}");
        if (_webView?.CoreWebView2 is null)
        {
            return Task.CompletedTask;
        }

        if (CanGoBack)
        {
            _webView.CoreWebView2.GoBack();
            return Task.CompletedTask;
        }

        return ExecuteScriptWithLoggingAsync("history.back();", "Browser GoBack script fallback");
    }

    public Task GoForwardAsync()
    {
        _ = _logger.LogInfoAsync($"Browser GoForward requested: canGoForward={CanGoForward}, hasCore={_webView?.CoreWebView2 is not null}");
        if (_webView?.CoreWebView2 is null)
        {
            return Task.CompletedTask;
        }

        if (CanGoForward)
        {
            _webView.CoreWebView2.GoForward();
            return Task.CompletedTask;
        }

        return ExecuteScriptWithLoggingAsync("history.forward();", "Browser GoForward script fallback");
    }

    public Task RefreshAsync()
    {
        _ = _logger.LogInfoAsync($"Browser Refresh requested: hasCore={_webView?.CoreWebView2 is not null}, currentUrl={_webView?.Source}");
        if (_webView?.CoreWebView2 is null)
        {
            return Task.CompletedTask;
        }

        _webView.CoreWebView2.Reload();
        return ExecuteScriptWithLoggingAsync("window.location.reload();", "Browser Refresh script fallback");
    }

    public Task StopAsync()
    {
        _ = _logger.LogInfoAsync($"Browser Stop requested: hasCore={_webView?.CoreWebView2 is not null}");
        _webView?.CoreWebView2?.Stop();
        return Task.CompletedTask;
    }

    public async Task GoHomeAsync()
    {
        var homeUrl = _config.Browser.HomeUrl;
        if (string.Equals(homeUrl, AppDefaults.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
        {
            await NavigateBookmarksHomeAsync();
            return;
        }

        await NavigateAsync(homeUrl);
    }

    public Task<string> GetCurrentUrlAsync()
    {
        if (_isShowingBookmarksHome)
        {
            return Task.FromResult(AppDefaults.DefaultHomeUrl);
        }

        return Task.FromResult(_webView?.Source?.ToString() ?? string.Empty);
    }
    public Task<string> GetCurrentTitleAsync() => Task.FromResult(_webView?.CoreWebView2?.DocumentTitle ?? string.Empty);

    public async Task<bool> ToggleMediaPlayPauseAsync()
    {
        if (_webView?.CoreWebView2 is null)
        {
            return false;
        }

        const string script = """
            (() => {
              try {
                const mediaNodes = [...document.querySelectorAll('video, audio')];
                const preferred = mediaNodes.find(m => !m.paused && !m.ended)
                  || mediaNodes.find(m => m.readyState > 0)
                  || mediaNodes[0];

                if (preferred) {
                  if (preferred.paused) {
                    const playResult = preferred.play();
                    if (playResult && typeof playResult.catch === 'function') {
                      playResult.catch(() => {});
                    }
                  } else {
                    preferred.pause();
                  }
                  return true;
                }

                const activeButton = document.querySelector(
                  '[aria-label*="暂停"],[aria-label*="播放"],.bpx-player-ctrl-play,.bilibili-player-video-btn-start'
                );
                if (activeButton instanceof HTMLElement) {
                  activeButton.click();
                  return true;
                }

                document.dispatchEvent(new KeyboardEvent('keydown', { key: 'MediaPlayPause', code: 'MediaPlayPause', bubbles: true }));
                document.dispatchEvent(new KeyboardEvent('keyup', { key: 'MediaPlayPause', code: 'MediaPlayPause', bubbles: true }));
                return false;
              } catch {
                return false;
              }
            })();
            """;

        try
        {
            var resultJson = await _webView.CoreWebView2.ExecuteScriptAsync(script);
            var result = JsonSerializer.Deserialize<bool>(resultJson);
            await _logger.LogInfoAsync($"Browser ToggleMediaPlayPause requested: hasCore=True, currentUrl={_webView.Source}, result={result}");
            return result;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync("Toggle media play/pause failed.", ex);
            return false;
        }
    }

    private async Task ExecuteScriptWithLoggingAsync(string script, string operation)
    {
        if (_webView?.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            await _webView.CoreWebView2.ExecuteScriptAsync(script);
            await _logger.LogInfoAsync($"{operation} executed.");
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync($"{operation} failed.", ex);
        }
    }

    private async Task NavigateBookmarksHomeAsync()
    {
        if (_webView?.CoreWebView2 is null)
        {
            return;
        }

        var bookmarks = await _bookmarkService.GetAllAsync();
        var html = BuildBookmarksHomeHtml(bookmarks);
        _isShowingBookmarksHome = true;
        _webView.NavigateToString(html);
        BrowserStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static readonly Lazy<string> BookmarksHomeCss = new(LoadBookmarksHomeCss);

    private static string LoadBookmarksHomeCss()
    {
        var assembly = Assembly.GetExecutingAssembly();
        const string resourceName = "FloatBrowser.App.Resources.BookmarksHome.css";
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static (string ThemeName, string AccentHex, string AccentHoverHex, string AccentFgHex) GetThemeTokens()
    {
        var isDark = false;
        var accent = Color.FromRgb(0x00, 0x67, 0xC0);

        if (System.Windows.Application.Current is { } app)
        {
            if (app.TryFindResource("SolidBackgroundFillColorBaseBrush") is SolidColorBrush bgBrush)
            {
                var c = bgBrush.Color;
                var luminance = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
                isDark = luminance < 0.5;
            }

            if (app.TryFindResource("AccentFillColorDefaultBrush") is SolidColorBrush accentBrush)
            {
                accent = accentBrush.Color;
            }
        }

        var accentLum = (0.2126 * accent.R + 0.7152 * accent.G + 0.0722 * accent.B) / 255.0;
        var accentFgHex = accentLum > 0.55 ? "#000000" : "#ffffff";
        var hoverDelta = isDark ? -18 : -14;
        var accentHover = Color.FromRgb(
            (byte)Math.Clamp(accent.R + hoverDelta, 0, 255),
            (byte)Math.Clamp(accent.G + hoverDelta, 0, 255),
            (byte)Math.Clamp(accent.B + hoverDelta, 0, 255));

        return (
            isDark ? "dark" : "light",
            $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}",
            $"#{accentHover.R:X2}{accentHover.G:X2}{accentHover.B:X2}",
            accentFgHex);
    }

    private static string BuildBookmarksHomeHtml(IReadOnlyList<BookmarkItem> bookmarks)
    {
        var (themeName, accentHex, accentHoverHex, accentFgHex) = GetThemeTokens();
        var css = BookmarksHomeCss.Value;

        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html>");
        sb.AppendLine($"<html lang=\"zh-CN\" data-theme=\"{themeName}\"><head><meta charset=\"utf-8\"/>");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>");
        sb.AppendLine("<title>书签主页 - FloatBrowser</title>");
        sb.AppendLine("<style>");
        sb.AppendLine($":root {{ --accent: {accentHex}; --accent-hover: {accentHoverHex}; --accent-fg: {accentFgHex}; }}");
        sb.AppendLine(css);
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<main class=\"page\">");
        sb.AppendLine("<header class=\"page-header\">");
        sb.AppendLine("<h1>书签主页</h1>");
        sb.AppendLine($"<span class=\"meta\">共 {bookmarks.Count} 个书签</span>");
        sb.AppendLine("</header>");
        sb.AppendLine("<div class=\"toolbar\">");
        sb.AppendLine("<button id=\"toggle-delete\" type=\"button\">删除模式</button>");
        sb.AppendLine("<button id=\"select-all\" type=\"button\" disabled>全选</button>");
        sb.AppendLine("<button id=\"delete-selected\" type=\"button\" class=\"primary\" disabled>删除选中</button>");
        sb.AppendLine("</div>");

        if (bookmarks.Count == 0)
        {
            sb.AppendLine("<section class=\"empty-state\" aria-label=\"暂无书签\">");
            sb.AppendLine("<div class=\"empty-icon\" aria-hidden=\"true\"><svg width=\"20\" height=\"20\" viewBox=\"0 0 20 20\" fill=\"currentColor\"><path d=\"M5 3.5A1.5 1.5 0 0 1 6.5 2h7A1.5 1.5 0 0 1 15 3.5v13.7a.5.5 0 0 1-.82.38L10 14.08l-4.18 3.5a.5.5 0 0 1-.82-.38V3.5Z\"/></svg></div>");
            sb.AppendLine("<p class=\"empty-title\">暂无书签</p>");
            sb.AppendLine("<p class=\"empty-desc\">可以通过顶部工具栏「更多 → 添加书签」或系统菜单将当前网页保存到这里。</p>");
            sb.AppendLine("</section>");
        }
        else
        {
            sb.AppendLine("<ul class=\"bookmark-list\">");
            foreach (var item in bookmarks.OrderByDescending(x => x.CreatedAt))
            {
                var title = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(item.Title) ? item.Url : item.Title);
                var url = WebUtility.HtmlEncode(item.Url);
                var createdAt = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture);
                sb.AppendLine("<li class=\"bookmark-item\">");
                sb.AppendLine($"<input class=\"select-col\" type=\"checkbox\" aria-label=\"选择 {title}\" data-url=\"{url}\" data-created-at=\"{createdAt}\" />");
                sb.AppendLine("<div class=\"bookmark-content\">");
                sb.AppendLine($"<a class=\"bookmark-title\" href=\"{url}\">{title}</a>");
                sb.AppendLine($"<span class=\"bookmark-url\">{url}</span>");
                sb.AppendLine("</div>");
                sb.AppendLine("</li>");
            }

            sb.AppendLine("</ul>");
        }

        sb.AppendLine("</main>");
        sb.AppendLine("<script>");
        sb.AppendLine("(() => {");
        sb.AppendLine("  const toggleBtn = document.getElementById('toggle-delete');");
        sb.AppendLine("  const selectAllBtn = document.getElementById('select-all');");
        sb.AppendLine("  const deleteBtn = document.getElementById('delete-selected');");
        sb.AppendLine("  const checkboxes = Array.from(document.querySelectorAll('input.select-col'));");
        sb.AppendLine("  const items = Array.from(document.querySelectorAll('.bookmark-item'));");
        sb.AppendLine("  let deleteMode = false;");
        sb.AppendLine("  if (checkboxes.length === 0 && toggleBtn) { toggleBtn.disabled = true; }");
        sb.AppendLine("  const updateSelectionButtons = () => {");
        sb.AppendLine("    const checkedCount = checkboxes.filter(x => x.checked).length;");
        sb.AppendLine("    const allChecked = checkboxes.length > 0 && checkedCount === checkboxes.length;");
        sb.AppendLine("    if (selectAllBtn) {");
        sb.AppendLine("      selectAllBtn.disabled = !deleteMode || checkboxes.length === 0;");
        sb.AppendLine("      selectAllBtn.textContent = allChecked ? '取消全选' : '全选';");
        sb.AppendLine("    }");
        sb.AppendLine("    if (deleteBtn) {");
        sb.AppendLine("      deleteBtn.disabled = !deleteMode || checkedCount === 0;");
        sb.AppendLine("      deleteBtn.textContent = checkedCount > 0 ? `删除选中 (${checkedCount})` : '删除选中';");
        sb.AppendLine("    }");
        sb.AppendLine("  };");
        sb.AppendLine("  const setDeleteMode = (enabled) => {");
        sb.AppendLine("    deleteMode = enabled;");
        sb.AppendLine("    document.body.classList.toggle('delete-mode', enabled);");
        sb.AppendLine("    if (toggleBtn) toggleBtn.textContent = enabled ? '退出删除模式' : '删除模式';");
        sb.AppendLine("    if (!enabled) { checkboxes.forEach(x => x.checked = false); }");
        sb.AppendLine("    updateSelectionButtons();");
        sb.AppendLine("  };");
        sb.AppendLine("  toggleBtn?.addEventListener('click', () => setDeleteMode(!deleteMode));");
        sb.AppendLine("  selectAllBtn?.addEventListener('click', () => {");
        sb.AppendLine("    const shouldSelectAll = checkboxes.some(x => !x.checked);");
        sb.AppendLine("    checkboxes.forEach(x => x.checked = shouldSelectAll);");
        sb.AppendLine("    updateSelectionButtons();");
        sb.AppendLine("  });");
        sb.AppendLine("  checkboxes.forEach(box => box.addEventListener('change', updateSelectionButtons));");
        sb.AppendLine("  items.forEach(li => li.addEventListener('click', (e) => {");
        sb.AppendLine("    if (!deleteMode) return;");
        sb.AppendLine("    if (e.target instanceof HTMLInputElement) return;");
        sb.AppendLine("    const box = li.querySelector('input.select-col');");
        sb.AppendLine("    if (box) { box.checked = !box.checked; updateSelectionButtons(); }");
        sb.AppendLine("  }));");
        sb.AppendLine("  deleteBtn?.addEventListener('click', () => {");
        sb.AppendLine("    const selected = checkboxes.filter(x => x.checked).map(x => ({");
        sb.AppendLine("      url: x.dataset.url || '',");
        sb.AppendLine("      createdAt: x.dataset.createdAt || ''");
        sb.AppendLine("    }));");
        sb.AppendLine("    if (selected.length === 0 || !window.chrome?.webview) return;");
        sb.AppendLine("    deleteBtn.disabled = true;");
        sb.AppendLine("    window.chrome.webview.postMessage({ action: 'deleteBookmarks', items: selected });");
        sb.AppendLine("  });");
        sb.AppendLine("})();");
        sb.AppendLine("</script>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        _ = HandleWebMessageAsync(e.WebMessageAsJson);
    }

    private async Task HandleWebMessageAsync(string webMessageJson)
    {
        try
        {
            using var document = JsonDocument.Parse(webMessageJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("action", out var actionElement))
            {
                return;
            }

            var action = actionElement.GetString();
            if (!string.Equals(action, "deleteBookmarks", StringComparison.Ordinal))
            {
                return;
            }

            if (!root.TryGetProperty("items", out var itemsElement) || itemsElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var item in itemsElement.EnumerateArray())
            {
                var url = item.TryGetProperty("url", out var urlElement) ? urlElement.GetString() : null;
                var createdAtRaw = item.TryGetProperty("createdAt", out var createdAtElement) ? createdAtElement.GetString() : null;
                if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(createdAtRaw))
                {
                    continue;
                }

                if (!DateTime.TryParse(createdAtRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var createdAt))
                {
                    continue;
                }

                await _bookmarkService.DeleteAsync(new BookmarkItem { Url = url, CreatedAt = createdAt });
            }

            await NavigateBookmarksHomeAsync();
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync("Handle web message failed.", ex);
        }
    }
}
