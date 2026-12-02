#region

using Avalonia;

#endregion

namespace GeoAlign.Desktop;

file static class Program
{
   [STAThread]
   public static void Main(string[] args) => BuildAvaloniaApp()
     .StartWithClassicDesktopLifetime(args);

   private static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
                                                             .UsePlatformDetect()
                                                             .WithInterFont()
                                                             .LogToTrace();
}