using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AudioControl.App;

public partial class MixerView : UserControl
{
    public MixerView() => InitializeComponent();

    private void ChooseMixedVolume(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider { DataContext: MixerControlRow { HasSliderValue: false } row } slider &&
            slider.Template.FindName("PART_Track", slider) is Track track)
        {
            // Moving to the current anchor raises no ValueChanged event on a mixed slider.
            var value = track.ValueFromPoint(e.GetPosition(track));
            if (double.IsFinite(value) && Math.Round(value) == slider.Value)
                row.SliderValue = (int)slider.Value;
        }
    }
}
