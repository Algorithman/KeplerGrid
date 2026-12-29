using Avalonia;
using Avalonia.Headless;
using Avalonia.Platform;
using Avalonia.Skia;

[assembly: AvaloniaTestApplication(typeof(KeplerGrid.Tests.Avalonia.TestAppBuilder))]

namespace KeplerGrid.Tests.Avalonia;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        // Real Skia rendering (not the headless drawing stub) so that frame
        // capture works for view-layer tests (M9 onward).
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions
        {
            UseHeadlessDrawing = false,
            FrameBufferFormat = PixelFormat.Bgra8888
        });
}
