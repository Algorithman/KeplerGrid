using Avalonia;
using Avalonia.Markup.Xaml;

namespace KeplerGrid.Tests.Avalonia;

public class TestApp : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}
