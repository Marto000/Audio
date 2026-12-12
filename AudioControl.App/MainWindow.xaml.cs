using System.Windows;

namespace AudioControl.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control &&
                SearchBox.IsVisible)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                args.Handled = true;
            }
        };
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
