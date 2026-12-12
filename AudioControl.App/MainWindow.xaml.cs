using System.Windows;

namespace AudioControl.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Closed += (_, _) =>
        {
            if (DataContext is ShellViewModel shell)
                shell.Navigated -= ResetPageScroll;
        };
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.OldValue is ShellViewModel previous)
            previous.Navigated -= ResetPageScroll;
        if (args.NewValue is ShellViewModel current)
            current.Navigated += ResetPageScroll;
    }

    private void ResetPageScroll() => PageScroll.ScrollToTop();
}
