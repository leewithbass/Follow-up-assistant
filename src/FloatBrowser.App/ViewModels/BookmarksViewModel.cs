using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatBrowser.App.Application;
using FloatBrowser.App.Domain;

namespace FloatBrowser.App.ViewModels;

public partial class BookmarksViewModel : ObservableObject
{
    private readonly IBookmarkService _bookmarkService;
    private readonly List<BookmarkItem> _allItems = [];

    public ObservableCollection<BookmarkItem> Items { get; } = [];

    [ObservableProperty] private BookmarkItem? selectedItem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText), nameof(SelectionHint), nameof(HasSelection), nameof(CanOpenSelected))]
    private int selectedCount;

    [ObservableProperty] private string searchQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private int totalCount;

    public bool IsEmpty => Items.Count == 0;
    public bool HasSelection => SelectedCount > 0 || SelectedItem is not null;
    public bool CanOpenSelected => SelectedCount == 1 || (SelectedCount == 0 && SelectedItem is not null);

    public string SummaryText =>
        SelectedCount > 0
            ? $"共 {TotalCount} 个书签 · 已选 {SelectedCount} 项"
            : $"共 {TotalCount} 个书签";

    public string SelectionHint =>
        SelectedCount > 1
            ? $"已选中 {SelectedCount} 项，可批量删除"
            : "双击书签直接打开 · 支持 Ctrl / Shift 多选";

    public event EventHandler<BookmarkItem>? OpenRequested;

    public BookmarksViewModel(IBookmarkService bookmarkService)
    {
        _bookmarkService = bookmarkService;
    }

    partial void OnSearchQueryChanged(string value)
    {
        ApplyFilter();
    }

    public async Task InitializeAsync()
    {
        _allItems.Clear();
        var loaded = await _bookmarkService.GetAllAsync();
        _allItems.AddRange(loaded.OrderByDescending(x => x.CreatedAt));
        TotalCount = _allItems.Count;
        ApplyFilter();
    }

    public void UpdateSelectionCount(int count)
    {
        SelectedCount = count;
    }

    [RelayCommand]
    public Task OpenAsync()
    {
        if (SelectedItem is not null)
        {
            OpenRequested?.Invoke(this, SelectedItem);
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    public async Task DeleteAsync()
    {
        if (SelectedItem is null) return;
        await _bookmarkService.DeleteAsync(SelectedItem);
        await InitializeAsync();
    }

    public async Task DeleteSelectedAsync(IReadOnlyList<BookmarkItem> selectedItems)
    {
        if (selectedItems.Count == 0)
        {
            return;
        }

        foreach (var item in selectedItems)
        {
            await _bookmarkService.DeleteAsync(item);
        }

        await InitializeAsync();
    }

    private void ApplyFilter()
    {
        Items.Clear();
        var query = SearchQuery?.Trim();
        IEnumerable<BookmarkItem> filtered = _allItems;
        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = _allItems.Where(x =>
                (!string.IsNullOrWhiteSpace(x.Title) && x.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(x.Url) && x.Url.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        foreach (var item in filtered)
        {
            Items.Add(item);
        }

        OnPropertyChanged(nameof(IsEmpty));
    }
}
