using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatBrowser.App.Application;
using FloatBrowser.App.Domain;
using FloatBrowser.App.Interop;
using FloatBrowser.App.ViewModels;

namespace FloatBrowser.App.Views;

public partial class BookmarksWindow : Window
{
    private readonly BookmarksViewModel _viewModel;
    public string? SelectedUrl { get; private set; }

    public BookmarksWindow(IBookmarkService bookmarkService)
    {
        InitializeComponent();
        WindowAppearanceHelper.Attach(this);
        _viewModel = new BookmarksViewModel(bookmarkService);
        _viewModel.OpenRequested += (_, item) =>
        {
            SelectedUrl = item.Url;
            DialogResult = true;
        };
        DataContext = _viewModel;
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _viewModel.UpdateSelectionCount(BookmarksList.SelectedItems.Count);
    }

    private async void OnListMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (BookmarksList.SelectedItems.Count == 1 && _viewModel.SelectedItem is not null)
        {
            await _viewModel.OpenAsync();
        }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        var selectedItems = BookmarksList.SelectedItems.Cast<BookmarkItem>().ToList();
        if (selectedItems.Count == 0 && _viewModel.SelectedItem is not null)
        {
            selectedItems.Add(_viewModel.SelectedItem);
        }

        if (selectedItems.Count == 0)
        {
            return;
        }

        var confirmMessage = selectedItems.Count > 1
            ? $"确定删除选中的 {selectedItems.Count} 个书签吗？"
            : "确定删除这条书签吗？";
        if (MessageBox.Show(this, confirmMessage, "删除书签", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.DeleteSelectedAsync(selectedItems);
        _viewModel.UpdateSelectionCount(BookmarksList.SelectedItems.Count);
    }

    private async void OnOpen(object sender, RoutedEventArgs e) => await _viewModel.OpenAsync();

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
