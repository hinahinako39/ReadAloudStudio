using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace ReadAloudStudio;

public enum ThemeMode { System, Light, Dark }

public static class ThemeManager
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int WmSettingChange = 0x001A, WmThemeChanged = 0x031A;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private static ResourceDictionary? palette;
    private static ThemeMode effectiveMode = ThemeMode.Light;
    public static ThemeMode Mode { get; private set; } = ThemeMode.System;

    internal static void Initialize()
    {
        var saved = Preferences.Current.UiTheme;
        var mode = Enum.TryParse<ThemeMode>(saved, true, out var value) && Enum.IsDefined(value)
            ? value : ThemeMode.System;
        SetMode(mode, persist: false);
    }

    public static void Apply(ThemeMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var dispatcher = Application.Current.Dispatcher;
        if (dispatcher.CheckAccess()) SetMode(mode, persist: true);
        else dispatcher.Invoke(() => SetMode(mode, persist: true));
    }

    private static void SetMode(ThemeMode mode, bool persist)
    {
        var effective = mode == ThemeMode.System ? ReadWindowsTheme() : mode;
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        int index = palette == null ? -1 : dictionaries.IndexOf(palette);
        ResourceDictionary? next = null;
        if (index < 0 || effective != effectiveMode)
            next = new ResourceDictionary {
                Source = new Uri($"/ReadAloudStudio;component/Theme.{effective}.xaml", UriKind.Relative)
            };

        if (persist) Preferences.Current.SaveTheme(mode);
        Mode = mode;
        if (next == null) return;
        if (index < 0) dictionaries.Insert(0, next);
        else dictionaries[index] = next;
        palette = next;
        effectiveMode = effective;
        foreach (Window window in Application.Current.Windows)
            SetTitleBar(new WindowInteropHelper(window).Handle);
    }

    private static ThemeMode ReadWindowsTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Personalize);
            return key?.GetValue("AppsUseLightTheme") is 0 ? ThemeMode.Dark : ThemeMode.Light;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            return ThemeMode.Light;
        }
    }

    internal static void WindowSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper((Window)sender!).Handle;
        HwndSource.FromHwnd(handle).AddHook(WindowMessage);
        RefreshSystemMode();
        SetTitleBar(handle);
    }

    private static nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (Mode == ThemeMode.System && message is WmSettingChange or WmThemeChanged)
            Application.Current?.Dispatcher.BeginInvoke(new Action(RefreshSystemMode));
        return 0;
    }

    private static void RefreshSystemMode()
    {
        if (Mode == ThemeMode.System && Application.Current is { Dispatcher.HasShutdownStarted: false })
            SetMode(ThemeMode.System, persist: false);
    }

    private static void SetTitleBar(nint handle)
    {
        if (handle == 0) return;
        int dark = effectiveMode == ThemeMode.Dark ? 1 : 0;
        DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
