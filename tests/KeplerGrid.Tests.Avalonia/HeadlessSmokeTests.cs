using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public class HeadlessSmokeTests
{
    [AvaloniaFact]
    public void Headless_platform_boots_and_renders_a_window()
    {
        var window = new Window
        {
            Width = 400,
            Height = 300,
            Content = new TextBlock { Text = "KeplerGrid", Foreground = Brushes.Black }
        };

        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(window.CaptureRenderedFrame());

        window.Close();
    }
}
