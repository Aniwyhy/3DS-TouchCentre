using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace TouchCentre.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // One instance only: a second one could not bind the port and would fight over the config.
        using var mutex = new Mutex(true, "3DS-TouchCentre", out var first);
        if (!first) return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}

internal sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://TouchCentre/")) { Source = new Uri("avares://TouchCentre/Theme.axaml") });
        RequestedThemeVariant = ThemeVariant.Light;
        Name = "TouchCentre";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
