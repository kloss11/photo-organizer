using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Infrastructure.Diagnostics;
using PhotoOrganizer.Infrastructure.FileSystem;
using PhotoOrganizer.Infrastructure.Metadata;
using PhotoOrganizer.Infrastructure.Settings;
using PhotoOrganizer.Infrastructure.Undo;

namespace PhotoOrganizer.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Rejestruje pełny zestaw adapterów opartych o <c>System.IO</c> (desktop: Windows/macOS/Linux).
    /// Sygnatura z <see cref="IConfiguration"/> dla spójności z konwencją repozytorium (ProjectClub).
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSharedInfrastructure(configuration);

        services.AddSingleton<IFileSystemProbe, FileSystemProbe>();
        services.AddSingleton<IMediaContentSource, FileSystemContentSource>();
        services.AddSingleton<IMediaScanner, FileSystemMediaScanner>();
        services.AddSingleton<IFileMover, FileSystemMover>();
        services.AddSingleton<IUndoLogStore, JsonlUndoLogStore>();
        services.AddSingleton<IExternalLauncher, ExternalLauncher>();

        return services;
    }

    /// <summary>
    /// Adaptery niezależne od magazynu plików — używane przez KAŻDĄ platformę, także Androida,
    /// który resztę portów (skan, przenoszenie, undo) realizuje przez SAF.
    /// </summary>
    public static IServiceCollection AddSharedInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<ICaptureDateReader, MetadataExtractorCaptureDateReader>();

        var settingsPath = configuration["PhotoOrganizer:SettingsPath"];
        services.AddSingleton<ISettingsStore>(_ => new JsonSettingsStore(settingsPath));

        services.AddSingleton<IAppDiagnostics, FileAppDiagnostics>();

        return services;
    }
}
