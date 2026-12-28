using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent2;
using Sortable.Avalonia.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace Sortable.Avalonia.Tests;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
}

public class TestApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new Fluent2Theme());
    }
}
