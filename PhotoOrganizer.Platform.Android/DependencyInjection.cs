using System.Globalization;
using Android.Content;
using Microsoft.Extensions.DependencyInjection;
using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Infrastructure.Undo;
using PhotoOrganizer.Platform.Android.Diagnostics;
using PhotoOrganizer.Platform.Android.Saf;

namespace PhotoOrganizer.Platform.Android;

public static class DependencyInjection
{
    /// <summary>
    /// Rejestruje adaptery Androida: dostęp do plików przez Storage Access Framework
    /// (skan, przenoszenie, odczyt zawartości) oraz logi cofania w prywatnym katalogu aplikacji.
    /// </summary>
    public static IServiceCollection AddAndroidPlatform(this IServiceCollection services, Context context)
    {
        var resolver = context.ContentResolver
                       ?? throw new InvalidOperationException("Brak ContentResolver w kontekście aplikacji.");

        services.AddSingleton(new SafDocumentTree(resolver));
        services.AddSingleton<IFileSystemProbe, SafPathProbe>();
        services.AddSingleton<IMediaContentSource, SafContentSource>();
        services.AddSingleton<IMediaScanner, SafMediaScanner>();
        services.AddSingleton<IFileMover, SafFileMover>();
        services.AddSingleton<IExternalLauncher>(_ => new AndroidExternalLauncher(context));

        // Obszarem roboczym jest drzewo SAF, a nie ścieżka — logi cofania trzymamy lokalnie,
        // w katalogu prywatnym aplikacji, w podkatalogu wyznaczonym przez URI drzewa.
        var undoRoot = Path.Combine(
            context.FilesDir?.AbsolutePath ?? Path.GetTempPath(), "undo");
        services.AddSingleton<IUndoLogStore>(
            _ => new JsonlUndoLogStore(area => Path.Combine(undoRoot, WorkingAreaKey(area))));

        return services;
    }

    /// <summary>Stabilny, bezpieczny dla systemu plików klucz katalogu dla danego URI drzewa.</summary>
    private static string WorkingAreaKey(string workingArea)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(workingArea));
        return Convert.ToHexString(bytes, 0, 8).ToLower(CultureInfo.InvariantCulture);
    }
}
