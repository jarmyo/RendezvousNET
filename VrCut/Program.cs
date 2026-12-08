using Avalonia;

namespace VrCut;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "VrCut cortar <carpeta>": batch mode in the terminal, without the window.
        if (args.Length > 0 && args[0] == "cortar")
            return Services.BatchCut.RunAsync(args).GetAwaiter().GetResult();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
