using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AudioControl.App;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class WindowLayoutTests
{
    [Fact]
    public void NegativeCoordinatesRemainOnTheSecondaryMonitorAtItsNewScale()
    {
        var result = WindowLayout.Fit(new(-1750, 100, 800, 600, 96, true), -1920, 0, 0, 1040, 144, 320, 140);
        Assert.Equal(new WindowPlacement(-1750, 100, 1200, 900, 144, true), result);
    }

    [Fact]
    public void DisconnectedDisplayAndOversizedWindowAreRecoveredInsideTheWorkArea()
    {
        var result = WindowLayout.Fit(new(int.MaxValue, int.MinValue, int.MaxValue, 800), 40, 10, 1280, 730, 192, 320, 140);
        Assert.Equal(new WindowPlacement(40, 10, 1240, 720, 192), result);
    }

    [Fact]
    public void MinimumSizeAndTaskbarAreRespected()
    {
        var result = WindowLayout.Fit(new(1910, 1050, 100, 90), 0, 0, 1920, 1040, 120, 320, 140);
        Assert.Equal(new WindowPlacement(1520, 865, 400, 175, 120), result);
    }

    [Fact]
    public Task CompiledControlsTrackBothPalettes() => AudioEndpointViewModelTests.OnDispatcher(_ =>
    {
        static ResourceDictionary Load(string name) => (ResourceDictionary)Application.LoadComponent(
            new Uri($"/AudioControl.App;component/Themes/{name}.xaml", UriKind.Relative));

        var dark = Load("Dark");
        var light = Load("Light");
        Assert.Equal(dark.Keys.Cast<string>().Order(), light.Keys.Cast<string>().Order());
        var host = new StackPanel();
        host.Resources.MergedDictionaries.Add(dark);
        host.Resources.MergedDictionaries.Add(Load("Controls"));
        var button = new Button();
        host.Children.Add(button);
        host.Children.Add(new Slider());
        host.Children.Add(new TextBox());
        host.Children.Add(new ComboBox { ItemsSource = new[] { "A", "B" }, SelectedIndex = 0 });
        var microphone = new MicrophoneView();
        var duplication = new DuplicationView();
        host.Children.Add(microphone);
        host.Children.Add(duplication);
        host.Measure(new Size(400, 400));
        foreach (var panel in new[] { microphone.Content, duplication.Content })
        {
            var cards = Assert.IsType<StackPanel>(panel).Children.OfType<Border>().ToArray();
            Assert.True(cards.Length >= 3);
            Assert.All(cards, card => Assert.Same(host.FindResource("CardStyle"), card.Style));
        }
        Assert.Equal(Color.FromRgb(32, 32, 32), Assert.IsType<SolidColorBrush>(button.Background).Color);
        host.Resources.MergedDictionaries[0] = light;
        Assert.Equal(Colors.White, Assert.IsType<SolidColorBrush>(button.Background).Color);
        return Task.CompletedTask;
    });
}
