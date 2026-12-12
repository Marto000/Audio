using System.Windows;
using AudioControl.Core;
using Microsoft.Win32;

namespace AudioControl.App;

internal static class ThemeManager
{
    private static AppTheme? requested;

    internal static void Apply(Application app, AppTheme theme)
    {
        if (requested == null)
        {
            void OnSettingsChanged(object sender, UserPreferenceChangedEventArgs args) =>
                app.Dispatcher.InvokeAsync(() => Update(app));

            try
            {
                SystemEvents.UserPreferenceChanged += OnSettingsChanged;
                app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnSettingsChanged;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // In a non-interactive session only an explicit selection can refresh the theme.
            }
        }

        requested = theme;
        Update(app);
    }

    private static void Update(Application app)
    {
        var resources = app.Resources.MergedDictionaries;
        if (SystemParameters.HighContrast)
        {
            resources[0] = new ResourceDictionary
            {
                ["BackgroundBrush"] = SystemColors.WindowBrush,
                ["SurfaceBrush"] = SystemColors.WindowBrush,
                ["TextBrush"] = SystemColors.WindowTextBrush,
                ["MutedBrush"] = SystemColors.WindowTextBrush,
                ["AccentBrush"] = SystemColors.HotTrackBrush,
                ["AccentTextBrush"] = SystemColors.WindowBrush,
                ["BorderBrush"] = SystemColors.WindowTextBrush,
                ["HoverBrush"] = SystemColors.WindowBrush
            };
            return;
        }

        var theme = requested == AppTheme.Automatic ? (UsesLightTheme("AppsUseLightTheme", true) ? AppTheme.Light : AppTheme.Dark) : requested;
        var source = new Uri($"Themes/{theme}.xaml", UriKind.Relative);
        if (resources[0].Source != source)
            resources[0] = new ResourceDictionary { Source = source };
    }

    internal static bool LightTaskbar
    {
        get
        {
            var background = SystemColors.WindowColor;
            var light = 299 * background.R + 587 * background.G + 114 * background.B >= 128000;
            return SystemParameters.HighContrast ? light : UsesLightTheme("SystemUsesLightTheme", light);
        }
    }

    private static bool UsesLightTheme(string name, bool fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue(name) switch { 0 => false, 1 => true, _ => fallback };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            return fallback;
        }
    }
}
