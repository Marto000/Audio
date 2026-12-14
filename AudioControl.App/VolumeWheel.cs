using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace AudioControl.App;

public static class VolumeWheel
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(VolumeWheel), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(Slider slider) => (bool)slider.GetValue(EnabledProperty);
    public static void SetEnabled(Slider slider, bool value) => slider.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Slider slider)
            return;

        if ((bool)args.NewValue)
        {
            slider.PreviewMouseWheel += ChangeLevel;
            slider.PreviewMouseDown += Begin;
        }
        else
        {
            slider.PreviewMouseWheel -= ChangeLevel;
            slider.PreviewMouseDown -= Begin;
            if (slider.IsMouseCaptured)
                slider.ReleaseMouseCapture();
        }
    }

    private static void Begin(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.LeftButton == MouseButtonState.Pressed)
        {
            var slider = (Slider)sender;
            if (slider.Template.FindName("PART_Track", slider) is Track track)
                e.Handled = BeginDrag(slider, track, e.GetPosition(track).X);
        }
    }

    internal static bool BeginDrag(Slider slider, Track track, double x)
    {
        if (!slider.IsEnabled || slider.IsMouseCaptured || !slider.CaptureMouse())
            return false;

        var window = Window.GetWindow(slider);
        var row = slider.DataContext as MixerControlRow;
        if (row is not null)
            row.DragTargets = row.Targets;

        slider.PreviewMouseMove += Move;
        slider.PreviewMouseUp += Up;
        slider.PreviewKeyDown += KeyDown;
        slider.LostMouseCapture += End;
        slider.Unloaded += End;
        slider.DataContextChanged += Cancel;
        slider.IsEnabledChanged += Cancel;
        if (window is not null)
        {
            window.Deactivated += End;
            window.Closed += End;
        }

        slider.Focus();
        if (slider.IsMouseCaptured)
            SetPosition(slider, track, x);
        return true;

        void Move(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                SetPosition(slider, track, e.GetPosition(track).X);
            else
                End(sender, e);
            e.Handled = true;
        }

        void Up(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;
            SetPosition(slider, track, e.GetPosition(track).X);
            End(sender, e);
            e.Handled = true;
        }

        void KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;
            End(sender, e);
            e.Handled = true;
        }

        void Cancel(object sender, DependencyPropertyChangedEventArgs e) => End(sender, EventArgs.Empty);

        void End(object? sender, EventArgs e)
        {
            slider.PreviewMouseMove -= Move;
            slider.PreviewMouseUp -= Up;
            slider.PreviewKeyDown -= KeyDown;
            slider.LostMouseCapture -= End;
            slider.Unloaded -= End;
            slider.DataContextChanged -= Cancel;
            slider.IsEnabledChanged -= Cancel;
            if (window is not null)
            {
                window.Deactivated -= End;
                window.Closed -= End;
            }
            if (row is not null)
                row.DragTargets = null;
            if (slider.IsMouseCaptured)
                slider.ReleaseMouseCapture();
        }
    }

    internal static void SetPosition(Slider slider, Track track, double x)
    {
        var thumb = track.Thumb?.ActualWidth ?? 0;
        var width = track.ActualWidth - thumb;
        if (!slider.IsEnabled || width <= 0 || !double.IsFinite(x))
            return;

        var ratio = Math.Clamp((x - thumb / 2) / width, 0, 1);
        if (slider.IsDirectionReversed)
            ratio = 1 - ratio;
        var value = Math.Round(slider.Minimum + ratio * (slider.Maximum - slider.Minimum), MidpointRounding.AwayFromZero);
        slider.SetCurrentValue(Slider.ValueProperty, Math.Clamp(value, slider.Minimum, slider.Maximum));
        // A mixed group has an invisible thumb at 50. Clicking exactly there raises no ValueChanged.
        if (slider.DataContext is MixerControlRow { HasSliderValue: false } mixed)
            mixed.SliderValue = (int)slider.Value;
    }

    private static void ChangeLevel(object sender, MouseWheelEventArgs args)
    {
        var slider = (Slider)sender;
        args.Handled = TryAdjust(slider, Keyboard.Modifiers, slider.IsMouseOver, args.Delta);
    }

    internal static bool TryAdjust(Slider slider, ModifierKeys modifiers, bool hovered, int delta)
    {
        if (!slider.IsEnabled || !hovered || modifiers != ModifierKeys.Control || delta == 0 ||
            slider.DataContext is MixerControlRow { HasSliderValue: false })
            return false;

        var value = Math.Clamp(slider.Value + 2 * Math.Sign(delta), slider.Minimum, slider.Maximum);
        slider.SetCurrentValue(Slider.ValueProperty, value);
        return true;
    }
}
