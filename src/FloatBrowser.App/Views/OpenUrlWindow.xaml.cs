using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatBrowser.App.Config;
using FloatBrowser.App.Interop;
using FloatBrowser.App.ViewModels;

namespace FloatBrowser.App.Views;

public partial class OpenUrlWindow : Window
{
    public string Url { get; private set; }

    public OpenUrlWindow(string currentUrl)
    {
        InitializeComponent();
        WindowAppearanceHelper.Attach(this);
        Url = currentUrl;
        UrlTextBox.Text = currentUrl;
        Loaded += (_, _) =>
        {
            UrlTextBox.Focus();
            UrlTextBox.SelectAll();
        };
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var raw = UrlTextBox.Text?.Trim();
        if (string.Equals(raw, AppDefaults.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
        {
            Url = AppDefaults.DefaultHomeUrl;
            DialogResult = true;
            return;
        }

        var normalized = MainWindowViewModel.NormalizeUrl(raw);
        if (normalized is null)
        {
            ErrorTextBlock.Text = "请输入有效的网址，例如 https://example.com 或 example.com";
            ErrorTextBlock.Visibility = Visibility.Visible;
            UrlTextBox.Focus();
            UrlTextBox.SelectAll();
            return;
        }

        Url = normalized;
        DialogResult = true;
    }

    private void OnUrlTextChanged(object sender, TextChangedEventArgs e)
    {
        if (ErrorTextBlock.Visibility == Visibility.Visible)
        {
            ErrorTextBlock.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnUrlTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnOpen(sender, e);
        }
    }
}
