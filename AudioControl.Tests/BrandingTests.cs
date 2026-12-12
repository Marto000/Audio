using System.IO;
using System.Reflection.PortableExecutable;
using System.Windows;
using System.Windows.Media.Imaging;
using AudioControl.App;

namespace AudioControl.Tests;

public sealed class BrandingTests
{
    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    private static string IconPath(string name) => Path.Combine(AppContext.BaseDirectory, "Branding", name);

    [Fact]
    public Task WindowAndExecutableUseTheOfficialIcon() => AudioEndpointViewModelTests.OnDispatcher(_ =>
    {
        var window = new MainWindow();
        try
        {
            Assert.NotNull(window.Icon);
            var uri = new Uri("/AudioControl.App;component/Branding/principal.ico", UriKind.Relative);
            using var stream = Application.GetResourceStream(uri).Stream;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var original = File.ReadAllBytes(IconPath("principal.ico"));
            Assert.Equal(original, copy.ToArray());

            using var executable = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "AudioControl.App.exe"));
            using var pe = new PEReader(executable);
            var resources = pe.PEHeaders.PEHeader!.ResourceTableDirectory;
            var bytes = pe.GetSectionData(resources.RelativeVirtualAddress).GetContent(0, resources.Size).AsSpan();
            Assert.Equal(Sizes.Length, (int)BitConverter.ToUInt16(original, 4));
            for (int i = 0; i < Sizes.Length; i++)
            {
                int entry = 6 + 16 * i;
                int length = BitConverter.ToInt32(original, entry + 8);
                int offset = BitConverter.ToInt32(original, entry + 12);
                Assert.True(bytes.IndexOf(original.AsSpan(offset, length)) >= 0, $"Missing {Sizes[i]} px icon");
            }
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(true, "bandeja-oscura.ico")]
    [InlineData(false, "bandeja-clara.ico")]
    public Task TrayUsesOppositeContrastAtEverySize(bool lightTaskbar, string expected) =>
        AudioEndpointViewModelTests.OnDispatcher(_ =>
        {
            Assert.Equal(expected, DesktopTray.IconFile(lightTaskbar));
            using var stream = File.OpenRead(IconPath(expected));
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            Assert.Equal(Sizes, decoder.Frames.Select(frame => frame.PixelWidth).Order());
            return Task.CompletedTask;
        });
}
