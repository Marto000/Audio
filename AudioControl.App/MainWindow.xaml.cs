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

    private void ConfirmReset(object sender, RoutedEventArgs args)
    {
        if (DataContext is ShellViewModel shell && sender is System.Windows.Controls.Button button &&
            shell.TryFactoryReset(button.CommandParameter is true, message =>
                MessageBox.Show(this, message, shell.FactoryLabel, MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes))
            Close();
    }

    private void KeepPointerPosition(object sender, RequestBringIntoViewEventArgs args)
    {
        // WPF can request the entire control on mouse focus, even for an already clickable edge.
        // Leave keyboard navigation and explicit accessibility requests alone.
        if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed &&
            args.TargetObject is FrameworkElement { IsMouseOver: true, IsKeyboardFocusWithin: true })
            args.Handled = true;
    }

    private void ResetPageScroll() => PageScroll.ScrollToTop();
}
