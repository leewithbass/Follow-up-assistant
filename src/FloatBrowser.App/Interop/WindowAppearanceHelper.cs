using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FloatBrowser.App.Interop;

internal static class WindowAppearanceHelper
{
    public static void Attach(Window window, Border? micaSurface = null)
    {
        void RefreshDeferred()
        {
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Apply(window, micaSurface));
        }

        void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
            {
                RefreshDeferred();
            }
        }

        void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(SystemParameters.HighContrast))
            {
                RefreshDeferred();
            }
        }

        window.SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(window) is HwndSource source)
            {
                source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                {
                    if (msg is NativeMethods.WM_THEMECHANGED or NativeMethods.WM_SETTINGCHANGE)
                    {
                        RefreshDeferred();
                    }

                    return IntPtr.Zero;
                });
            }

            Apply(window, micaSurface);
        };

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        window.Closed += (_, _) =>
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        };
    }

    public static void Apply(Window window, Border? micaSurface = null)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var isHighContrast = SystemParameters.HighContrast;
        var isDark = IsDarkTheme();

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            var useDarkMode = isDark && !isHighContrast ? 1 : 0;
            _ = NativeMethods.DwmSetWindowAttribute(
                handle,
                NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                ref useDarkMode,
                sizeof(int));

            var cornerPreference = NativeMethods.DWMWCP_ROUND;
            _ = NativeMethods.DwmSetWindowAttribute(
                handle,
                NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                ref cornerPreference,
                sizeof(int));
        }

        var canUseMica = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)
                         && !isHighContrast
                         && window.Opacity >= 0.99;

        var hwndSource = HwndSource.FromHwnd(handle);

        if (canUseMica)
        {
            var margins = new NativeMethods.MARGINS
            {
                cxLeftWidth = -1,
                cxRightWidth = -1,
                cyTopHeight = -1,
                cyBottomHeight = -1
            };
            var extendHr = NativeMethods.DwmExtendFrameIntoClientArea(handle, ref margins);

            var backdropType = NativeMethods.DWMSBT_MAINWINDOW;
            var backdropHr = NativeMethods.DwmSetWindowAttribute(
                handle,
                NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE,
                ref backdropType,
                sizeof(int));

            if (extendHr == 0 && backdropHr == 0)
            {
                if (hwndSource?.CompositionTarget is not null)
                {
                    hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
                }

                window.Background = Brushes.Transparent;
                if (micaSurface is not null)
                {
                    micaSurface.Background = Brushes.Transparent;
                }

                return;
            }
        }

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            var backdropNone = NativeMethods.DWMSBT_NONE;
            _ = NativeMethods.DwmSetWindowAttribute(
                handle,
                NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE,
                ref backdropNone,
                sizeof(int));
        }

        var resetMargins = new NativeMethods.MARGINS();
        _ = NativeMethods.DwmExtendFrameIntoClientArea(handle, ref resetMargins);

        var fallbackColor = GetSolidBackgroundColor(isDark, isHighContrast);
        if (hwndSource?.CompositionTarget is not null)
        {
            hwndSource.CompositionTarget.BackgroundColor = fallbackColor;
        }

        if (isHighContrast)
        {
            window.SetResourceReference(Control.BackgroundProperty, SystemColors.WindowBrushKey);
        }
        else
        {
            window.SetResourceReference(Control.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        }

        if (micaSurface is not null)
        {
            if (isHighContrast)
            {
                micaSurface.SetResourceReference(Border.BackgroundProperty, SystemColors.ControlBrushKey);
            }
            else
            {
                micaSurface.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
            }
        }
    }

    private static bool IsDarkTheme()
    {
        if (System.Windows.Application.Current?.TryFindResource("SolidBackgroundFillColorBaseBrush") is SolidColorBrush brush)
        {
            var c = brush.Color;
            var luminance = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
            return luminance < 0.5;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // Ignore registry access failures and fall back to light theme.
        }

        return false;
    }

    private static Color GetSolidBackgroundColor(bool isDark, bool isHighContrast)
    {
        if (isHighContrast)
        {
            return SystemColors.WindowColor;
        }

        if (System.Windows.Application.Current?.TryFindResource("SolidBackgroundFillColorBaseBrush") is SolidColorBrush brush)
        {
            return brush.Color;
        }

        return isDark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
    }
}
