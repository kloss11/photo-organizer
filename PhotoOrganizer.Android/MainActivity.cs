using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Avalonia;
using Avalonia.Android;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotoOrganizer.Application;
using PhotoOrganizer.Infrastructure;
using PhotoOrganizer.Infrastructure.Diagnostics;
using PhotoOrganizer.Platform.Android;
using PhotoOrganizer.Presentation;
using PresentationApp = PhotoOrganizer.Presentation.App;

namespace PhotoOrganizer.Android;

/// <summary>
/// Głowa Androida. Buduje kontener z adapterami SAF i oddaje go współdzielonej klasie
/// <see cref="PresentationApp"/>, która pod tym lifetime'em pokazuje <c>MainView</c>.
/// </summary>
[Activity(
    Label = "PhotoOrganizer",
    Theme = "@style/PhotoOrganizerTheme",
    Icon = "@drawable/appicon",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation
                           | ConfigChanges.ScreenSize
                           | ConfigChanges.ScreenLayout
                           | ConfigChanges.UiMode
                           | ConfigChanges.SmallestScreenSize)]
public class MainActivity : AvaloniaMainActivity<PresentationApp>
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Globalny handler wyjątków — crash trafia do logu w prywatnym katalogu aplikacji.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            FileAppDiagnostics.Write("UnhandledException", e.ExceptionObject as Exception);

        var context = ApplicationContext ?? this;

        // Musi być ustawione ZANIM Avalonia zainicjalizuje aplikację (dzieje się w base.OnCreate).
        PresentationApp.ServicesFactory = () => BuildServiceProvider(context);

        base.OnCreate(savedInstanceState);
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .LogToTrace();

    private static IServiceProvider BuildServiceProvider(Context context)
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();

        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddApplication();

        // Wspólne adaptery (zegar, czytnik dat, ustawienia, diagnostyka) + dostęp do plików przez SAF.
        services.AddSharedInfrastructure(configuration);
        services.AddAndroidPlatform(context);

        services.AddPresentation();

        return services.BuildServiceProvider();
    }
}
