using Avalonia;
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotoOrganizer.Application;
using PhotoOrganizer.Infrastructure;
using PhotoOrganizer.Infrastructure.Diagnostics;
using PhotoOrganizer.Presentation;
using PresentationApp = PhotoOrganizer.Presentation.App;

namespace PhotoOrganizer.App;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // Globalny handler nieobsłużonych wyjątków — zapisuje crash do logu (lokalnie), zanim aplikacja padnie.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            FileAppDiagnostics.Write("UnhandledException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            FileAppDiagnostics.Write("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        // Głowa desktopowa dostarcza kontener z adapterami systemu plików.
        PresentationApp.ServicesFactory = BuildServiceProvider;

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static IServiceProvider BuildServiceProvider()
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();

        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddApplication();
        services.AddInfrastructure(configuration);
        services.AddPresentation();

        return services.BuildServiceProvider();
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<PresentationApp>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
