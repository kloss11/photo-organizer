using System.Collections.Concurrent;
using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Domain.Model;
using PhotoOrganizer.Domain.ValueObjects;

namespace PhotoOrganizer.Infrastructure.FileSystem;

/// <summary>
/// Surowy plik zwrócony przez enumerację konkretnego magazynu (system plików albo drzewo SAF).
/// Rozpoznanie typu, grupowanie i odczyt dat robi już <see cref="MediaScannerBase"/>.
/// </summary>
public readonly record struct RawFile(
    string Path,
    string Directory,
    string FileName,
    long Size,
    bool IsOnlineOnly,
    bool IsSymlink);

/// <summary>
/// Wspólna część skanowania, niezależna od magazynu: klasyfikacja rozszerzeń, raportowanie postępu,
/// równoległy odczyt dat i grupowanie plików towarzyszących. Konkretny magazyn dostarcza wyłącznie
/// enumerację (<see cref="EnumerateRaw"/>) — dzięki temu Android (SAF) i desktop dzielą tę samą logikę.
/// </summary>
public abstract class MediaScannerBase : IMediaScanner
{
    /// <summary>Katalog metadanych narzędzia (undo/backup) — nigdy nie skanowany.</summary>
    public const string MetadataDirectoryName = ".photoorganizer";

    private readonly ICaptureDateReader _dateReader;
    private readonly IFileSystemProbe _fileSystem;

    protected MediaScannerBase(ICaptureDateReader dateReader, IFileSystemProbe fileSystem)
    {
        _dateReader = dateReader;
        _fileSystem = fileSystem;
    }

    /// <summary>Enumeruje pliki obszaru roboczego, pomijając katalog metadanych narzędzia.</summary>
    protected abstract IEnumerable<RawFile> EnumerateRaw(string root, ScanScope scope, CancellationToken ct);

    /// <summary>
    /// Liczba równoległych odczytów dat. Android obniża ten limit, bo tam odczyt metadanych wymaga
    /// zbuforowania zawartości dokumentu w pamięci.
    /// </summary>
    protected virtual int MaxParallelism => Environment.ProcessorCount;

    public async Task<IReadOnlyList<MediaGroup>> ScanAsync(
        FilePath workingArea,
        OrganizeSettings settings,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var scanned = CollectCandidates(workingArea.Value, settings, progress, ct);

        // Równoległy odczyt dat tylko dla plików multimedialnych (sidecary dziedziczą datę grupy).
        var dated = new ConcurrentDictionary<string, MediaFile>(_fileSystem.PathComparer);
        var mediaCandidates = scanned.Where(s => s.Kind is not null).ToList();

        await Parallel.ForEachAsync(
            mediaCandidates,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism, CancellationToken = ct },
            async (candidate, token) =>
            {
                var allowMetadata = !(settings.SkipOnlineOnlyFiles && candidate.IsOnlineOnly);
                var date = await _dateReader
                    .ReadAsync(FilePath.From(candidate.Path), candidate.Kind!.Value, allowMetadata, token)
                    .ConfigureAwait(false);
                dated[candidate.Path] = candidate.ToMediaFile(date);
            }).ConfigureAwait(false);

        return BuildGroups(scanned, dated, settings);
    }

    private List<ScannedFile> CollectCandidates(
        string root,
        OrganizeSettings settings,
        IProgress<ScanProgress>? progress,
        CancellationToken ct)
    {
        var result = new List<ScannedFile>();
        var filesSeen = 0;
        var mediaFound = 0;

        foreach (var raw in EnumerateRaw(root, settings.ScanScope, ct))
        {
            ct.ThrowIfCancellationRequested();
            filesSeen++;

            var extension = NormalizeExtension(GetExtension(raw.FileName));
            var kind = settings.ClassifyExtension(extension);
            var isCompanion = settings.IsCompanionExtension(extension);

            // Ignorujemy pliki, które nie są ani obsługiwanymi mediami, ani plikami towarzyszącymi.
            if (kind is null && !isCompanion)
                continue;

            var baseName = GetBaseName(raw.FileName);

            result.Add(new ScannedFile(
                raw.Path, raw.Directory, raw.FileName, baseName, extension, kind, raw.Size, raw.IsOnlineOnly, raw.IsSymlink));
            if (kind is not null)
                mediaFound++;

            if (filesSeen % 128 == 0)
                progress?.Report(new ScanProgress(filesSeen, mediaFound, raw.Path));
        }

        progress?.Report(new ScanProgress(filesSeen, mediaFound, null));
        return result;
    }

    private IReadOnlyList<MediaGroup> BuildGroups(
        List<ScannedFile> scanned,
        ConcurrentDictionary<string, MediaFile> dated,
        OrganizeSettings settings)
    {
        if (!settings.KeepCompanionsTogether)
        {
            // Bez grupowania: każdy plik multimedialny to osobna grupa; sidecary są ignorowane.
            return scanned
                .Where(s => s.Kind is not null && dated.ContainsKey(s.Path))
                .Select(s => MediaGroup.Single(dated[s.Path]))
                .ToList();
        }

        var groups = new List<MediaGroup>();
        var byKey = new Dictionary<string, List<ScannedFile>>(_fileSystem.PathComparer);

        foreach (var file in scanned)
        {
            var key = _fileSystem.Combine(file.Directory, file.BaseName);
            if (!byKey.TryGetValue(key, out var list))
                byKey[key] = list = [];
            list.Add(file);
        }

        foreach (var (_, members) in byKey)
        {
            var mediaMembers = members.Where(m => m.Kind is not null && dated.ContainsKey(m.Path)).ToList();
            if (mediaMembers.Count == 0)
                continue; // Grupa bez pliku multimedialnego (np. osierocony XMP) — pomijamy.

            // Plik główny: najbardziej wiarygodne źródło daty, remis rozstrzyga nazwa (deterministycznie).
            var primaryScanned = mediaMembers
                .OrderBy(m => (int)dated[m.Path].CaptureDate.Source)
                .ThenBy(m => m.FileName, StringComparer.Ordinal)
                .First();

            var primary = dated[primaryScanned.Path];
            var companions = members
                .Where(m => !ReferenceEquals(m, primaryScanned))
                .Select(m => dated.TryGetValue(m.Path, out var mf) ? mf : m.ToMediaFile(CaptureDate.Undated()))
                .ToList();

            groups.Add(new MediaGroup(primary, companions));
        }

        return groups;
    }

    /// <summary>Rozszerzenie z nazwy pliku (z kropką) — bez <c>System.IO.Path</c>, bo nazwy SAF nie są ścieżkami.</summary>
    private static string GetExtension(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot <= 0 ? string.Empty : fileName[dot..];
    }

    private static string GetBaseName(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot <= 0 ? fileName : fileName[..dot];
    }

    private static string NormalizeExtension(string extension) =>
        string.IsNullOrEmpty(extension) ? string.Empty : extension.TrimStart('.').ToLowerInvariant();

    private sealed record ScannedFile(
        string Path,
        string Directory,
        string FileName,
        string BaseName,
        string Extension,
        MediaKind? Kind,
        long Size,
        bool IsOnlineOnly,
        bool IsSymlink)
    {
        public MediaFile ToMediaFile(CaptureDate date) =>
            new(FilePath.From(Path), FileName, BaseName, Extension, Kind ?? MediaKind.Image, Size, date, IsOnlineOnly, IsSymlink);
    }
}
