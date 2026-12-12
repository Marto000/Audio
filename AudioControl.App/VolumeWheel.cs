using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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
            slider.PreviewMouseWheel += ChangeLevel;
        else
            slider.PreviewMouseWheel -= ChangeLevel;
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
