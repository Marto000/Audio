using System.Windows;
using AudioControl.Core;
using AudioControl.Infrastructure;

namespace AudioControl.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var directory = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioControl");
        var log = new LocalErrorLog(System.IO.Path.Combine(directory, "logs"));
        DispatcherUnhandledException += (_, args) => log.Write("ui.unhandled", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error)
                log.Write("process.unhandled", error);
        };

        IPreferencesStore store = new JsonPreferencesStore(directory, log);
        MainWindow = new MainWindow { DataContext = new ShellViewModel(store, ApplyTheme) };
        MainWindow.Show();
    }

    private void ApplyTheme(AppTheme theme)
    {
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"Themes/{theme}.xaml", UriKind.Relative)
        };
    }
}
