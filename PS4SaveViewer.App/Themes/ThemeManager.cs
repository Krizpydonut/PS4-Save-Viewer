using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace PS4SaveViewer.App.Themes;

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

public static class ThemeManager
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int DwmwaUseImmersiveDarkMode = 20;

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PS4SaveViewer",
        "settings.json");

    private static bool _isInitialized;

    public static AppThemeMode CurrentMode { get; private set; } = AppThemeMode.System;
    public static bool IsDarkMode { get; private set; }
    public static string LastPs4Host { get; private set; } = string.Empty;
    public static int LastPs4Port { get; private set; } = 2121;
    public static int LastBinLoaderPort { get; private set; } = 9090;
    public static string LastDecryptOutputDir { get; private set; } = string.Empty;

    public static event EventHandler<bool>? ThemeChanged;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void Initialize()
    {
        if (_isInitialized) return;
        _isInitialized = true;

        var settings = LoadSettings();
        if (Enum.TryParse<AppThemeMode>(settings.ThemeMode, true, out var mode))
            CurrentMode = mode;
        LastPs4Host = settings.LastPs4Host ?? string.Empty;
        LastPs4Port = settings.LastPs4Port > 0 ? settings.LastPs4Port : 2121;
        LastBinLoaderPort = settings.LastBinLoaderPort > 0 ? settings.LastBinLoaderPort : 9090;
        LastDecryptOutputDir = settings.LastDecryptOutputDir ?? string.Empty;

        ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public static void Shutdown()
    {
        if (!_isInitialized) return;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _isInitialized = false;
    }

    public static void SetMode(AppThemeMode mode)
    {
        CurrentMode = mode;
        SaveSettings();
        ApplyTheme();
    }

    public static void SavePs4Connection(string host, int port)
    {
        LastPs4Host = host.Trim();
        LastPs4Port = port > 0 ? port : 2121;
        SaveSettings();
    }

    public static void SaveDecryptPreferences(int binLoaderPort, string outputDir)
    {
        LastBinLoaderPort = binLoaderPort > 0 ? binLoaderPort : 9090;
        LastDecryptOutputDir = outputDir.Trim();
        SaveSettings();
    }

    public static bool ReadSystemPrefersDark()
    {
        try
        {
            object? apps = Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", null);
            if (apps is int a) return a == 0;

            object? sys = Registry.GetValue(PersonalizeKey, "SystemUsesLightTheme", 1);
            return sys is int s && s == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void ApplyTheme()
    {
        bool dark = CurrentMode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => ReadSystemPrefersDark()
        };

        IsDarkMode = dark;

        var app = Application.Current;
        if (app is null) return;

        var uri = new Uri(
            dark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml",
            UriKind.Relative);

        var newDict = new ResourceDictionary { Source = uri };
        var merged = app.Resources.MergedDictionaries;

        // Remove any previous LightTheme/DarkTheme dictionary (including the initial App.xaml entry)
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            string? src = merged[i].Source?.OriginalString;
            if (src is not null &&
                (src.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                 src.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)))
            {
                merged.RemoveAt(i);
            }
        }

        merged.Add(newDict);

        foreach (Window win in app.Windows)
        {
            ApplyTitleBarTheme(win, dark);
        }

        ThemeChanged?.Invoke(null, dark);
    }

    public static void ApplyTitleBarTheme(Window window, bool? darkOverride = null)
    {
        bool dark = darkOverride ?? IsDarkMode;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int useDark = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows versions that do not support attribute 20
        }
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (CurrentMode == AppThemeMode.System &&
            e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            Application.Current?.Dispatcher.InvokeAsync(ApplyTheme);
        }
    }

    private sealed class UserSettings
    {
        public string ThemeMode { get; set; } = "System";
        public string? LastPs4Host { get; set; }
        public int LastPs4Port { get; set; } = 2121;
        public int LastBinLoaderPort { get; set; } = 9090;
        public string? LastDecryptOutputDir { get; set; }
    }

    private static UserSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new UserSettings();
            return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(SettingsPath)) ?? new UserSettings();
        }
        catch
        {
            return new UserSettings();
        }
    }

    private static void SaveSettings()
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var settings = new UserSettings
            {
                ThemeMode = CurrentMode.ToString(),
                LastPs4Host = LastPs4Host,
                LastPs4Port = LastPs4Port,
                LastBinLoaderPort = LastBinLoaderPort,
                LastDecryptOutputDir = LastDecryptOutputDir
            };
            string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore persistence errors
        }
    }
}
