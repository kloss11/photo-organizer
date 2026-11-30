using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using PhotoOrganizer.Presentation.ViewModels;
using PhotoOrganizer.Presentation.Views;

namespace PhotoOrganizer.Presentation;

/// <summary>
/// Współdzielona klasa aplikacji Avalonii. Głowa platformy (desktop / Android) buduje własny
/// kontener — z adapterami właściwymi dla systemu — i podstawia go przez <see cref="ServicesFactory"/>
/// zanim wystartuje Avalonia. Dzięki temu ta warstwa nie musi znać ani <c>Infrastructure</c>,
/// ani adapterów SAF Androida.
/// </summary>
public partial class App : Avalonia.Application
{
    /// <summary>Fabryka kontenera ustawiana przez głowę platformy przed startem Avalonii.</summary>
    public static Func<IServiceProvider>? ServicesFactory { get; set; }

    private IServiceProvider? _services;

    /// <summary>Kontener zbudowany przy inicjalizacji — dla widoków, które potrzebują usług doraźnie.</summary>
    public IServiceProvider Services =>
        _services ?? throw new InvalidOperationException("Kontener nie został jeszcze zbudowany.");

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        _services = ServicesFactory?.Invoke()
            ?? throw new InvalidOperationException(
                $"Ustaw {nameof(App)}.{nameof(ServicesFactory)} przed startem Avalonii.");

        switch (ApplicationLifetime)
        {
            // Desktop: pełne okno.
            case IClassicDesktopStyleApplicationLifetime desktop:
                var mainWindow = _services.GetRequiredService<MainWindow>();
                mainWindow.Icon = new WindowIcon(
                    AssetLoader.Open(new Uri("avares://PhotoOrganizer.Presentation/Assets/logo.ico")));
                desktop.MainWindow = mainWindow;
                break;

            // Android: pojedynczy widok osadzony w aktywności.
            case ISingleViewApplicationLifetime singleView:
                singleView.MainView = new MainView
                {
                    DataContext = _services.GetRequiredService<MainViewModel>()
                };
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
