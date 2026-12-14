using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AudioControl.App;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Theory]
    [InlineData(WindowFormat.Full, 980, 720)]
    [InlineData(WindowFormat.Compact, 480, 360)]
    [InlineData(WindowFormat.Ultra, 480, 200)]
    public Task ReleaseShellMatrixIsAccessibleWithoutTouchingAudio(WindowFormat format, int width, int height) =>
        OnDispatcher(async dispatcher =>
        {
            var store = new FakePreferences();
            var control = new FakeControl();
            var defaults = new FakeDefaults();
            var window = new MainWindow();
            void Apply(AppTheme theme)
            {
                var dictionaries = window.Resources.MergedDictionaries;
                var palette = (ResourceDictionary)Application.LoadComponent(
                    new Uri($"/AudioControl.App;component/Themes/{theme}.xaml", UriKind.Relative));
                if (dictionaries.Count > 1)
                    dictionaries.RemoveAt(1);
                dictionaries.Add(palette);
            }
            var shell = new ShellViewModel(store, Apply, new FakeMonitor(), control, defaults, new FakeSessionMonitor(),
                Rethrow, dispatcher);
            window.DataContext = shell;
            try
            {
                var root = Assert.IsType<Grid>(window.Content);
                var panels = root.Children.Cast<UIElement>().ToArray();
                Assert.Equal(3, panels.Length);
                var compactHost = Assert.IsType<ContentControl>(panels[1]);
                var compact = format == WindowFormat.Compact;
                var ultra = format == WindowFormat.Ultra;
                (format switch
                {
                    WindowFormat.Ultra => shell.UltraMode,
                    WindowFormat.Compact => shell.CompactMode,
                    _ => shell.FullMode
                }).Execute(null);
                foreach (var language in new[] { shell.UseEnglish, shell.UseSpanish })
                foreach (var theme in new[] { shell.UseDark, shell.UseLight })
                foreach (var mode in new[] { shell.UseBasic, shell.UseProfessional, shell.UseDeveloper })
                {
                    language.Execute(null);
                    theme.Execute(null);
                    mode.Execute(null);
                    await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    root.Measure(new Size(width, height));
                    root.Arrange(new Rect(0, 0, width, height));
                    root.UpdateLayout();
                    Assert.Equal(format, store.Current.Format);
                    Assert.Equal(mode == shell.UseDeveloper, shell.Developer);
                    Assert.Equal(mode == shell.UseBasic, shell.Basic);
                    Assert.Equal(language == shell.UseEnglish ? "en-US" : "es-ES", window.Language.IetfLanguageTag, true);
                    Assert.Equal(theme == shell.UseDark ? 20 : 244, Assert.IsType<SolidColorBrush>(window.Background).Color.R);
                    var panel = Assert.Single(panels, p => p.Visibility == Visibility.Visible);
                    Assert.Same(panels[ultra ? 0 : compact ? 1 : 2], panel);
                    Assert.Equal(compact, VisualTreeHelper.GetChildrenCount(compactHost) > 0);
                    var buttons = VisibleButtons(panel).ToArray();
                    var required = ultra || compact ? new[] { shell.FullMode } :
                        new[] { shell.OpenHome, shell.OpenProfiles, shell.OpenMixer, shell.OpenSettings, shell.UltraMode };
                    foreach (var command in required)
                    {
                        var button = Assert.Single(buttons, b => b.Command == command);
                        Assert.True(button.Focusable && button.IsTabStop && button.IsEnabled);
                        Assert.True(button.ActualWidth > 0 && button.ActualHeight > 0);
                        Assert.False(string.IsNullOrWhiteSpace(ultra || compact ? button.Content as string : AutomationProperties.GetName(button)));
                    }
                    Assert.Equal(!ultra && !compact && shell.Developer, buttons.Any(b => b.Command == shell.OpenDiagnostics));
                    Assert.Equal(!ultra && !compact && shell.Professional, buttons.Any(b => b.Command == shell.OpenMicrophone));
                    Assert.Equal(!ultra && !compact && shell.Professional, buttons.Any(b => b.Command == shell.OpenDuplication));
                }
                Assert.False(shell.Microphone.ShowActivity || shell.Duplication.IsActive);
                Assert.Empty(control.Writes);
                Assert.Empty(control.MuteRequests);
                Assert.Empty(defaults.Writes);
            }
            finally
            {
                window.Close();
                await Task.WhenAll(shell.Profiles.CloseAsync(), shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(),
                    shell.Duplication.CloseAsync(), shell.Microphone.CloseAsync());
            }
        });

    // IsVisible is always false on this offscreen tree. Skip collapsed ancestors explicitly.
    private static IEnumerable<Button> VisibleButtons(DependencyObject root)
    {
        if (root is UIElement { Visibility: not Visibility.Visible })
            yield break;
        if (root is Button button)
            yield return button;
        else
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in VisibleButtons(VisualTreeHelper.GetChild(root, i)))
                    yield return child;
    }
}
