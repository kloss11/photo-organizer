using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.QuickTime;
using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Domain.Model;
using PhotoOrganizer.Domain.Services;
using PhotoOrganizer.Domain.ValueObjects;

namespace PhotoOrganizer.Infrastructure.Metadata;

/// <summary>
/// Czyta datę wykonania biblioteką MetadataExtractor (obrazy: EXIF; wideo: QuickTime/MP4).
/// Łańcuch: EXIF Original → EXIF Digitized → QuickTime Created → data zapisu pliku →
/// data utworzenia pliku → data z nazwy pliku.
/// Każdy kandydat przechodzi kontrolę wiarygodności (<see cref="CaptureDateBounds"/>): daty sprzed 1950
/// (np. epoka QuickTime 1904-01-01 z wyzerowanego pola „creation time") i daty z przyszłości są odrzucane,
/// a łańcuch przechodzi do kolejnego źródła. NIGDY nie rzuca — błąd/uszkodzenie degraduje do kolejnego kroku.
/// Dostęp do bajtów i sygnatur czasowych idzie przez <see cref="IMediaContentSource"/>, dzięki czemu
/// ten sam łańcuch obsługuje pliki na dysku (desktop) i dokumenty SAF (Android).
/// </summary>
public sealed class MetadataExtractorCaptureDateReader : ICaptureDateReader
{
    private readonly IClock _clock;
    private readonly IMediaContentSource _content;

    public MetadataExtractorCaptureDateReader(IClock clock, IMediaContentSource content)
    {
        _clock = clock;
        _content = content;
    }

    public Task<CaptureDate> ReadAsync(FilePath path, MediaKind kind, bool allowMetadataRead, CancellationToken ct = default)
        => Task.FromResult(Read(path, kind, allowMetadataRead));

    private CaptureDate Read(FilePath path, MediaKind kind, bool allowMetadataRead)
    {
        // Daty EXIF/pliku to czas ścienny/lokalny, więc „dziś" również liczymy lokalnie.
        var today = DateOnly.FromDateTime(_clock.UtcNow.ToLocalTime().DateTime);

        if (allowMetadataRead)
        {
            var fromMetadata = kind == MediaKind.Image ? ReadImageDate(path) : ReadVideoDate(path);
            if (fromMetadata is { } captured && CaptureDateBounds.IsPlausible(captured.Value, today))
                return captured;
        }

        // Fallbacki na sygnaturach czasowych pliku (nie wymuszają pobrania placeholdera z chmury).
        if (ToDateOnly(_content.GetLastWriteTime(path)) is { } lastWrite &&
            CaptureDateBounds.IsPlausible(lastWrite, today))
            return CaptureDate.Dated(lastWrite, CaptureDateSource.FileLastWrite);

        if (ToDateOnly(_content.GetCreationTime(path)) is { } creation &&
            CaptureDateBounds.IsPlausible(creation, today))
            return CaptureDate.Dated(creation, CaptureDateSource.FileCreation);

        // Ostatnia deska ratunku: data zakodowana w nazwie pliku (IMG_20230415_… itp.).
        if (FileNameDateParser.TryParse(_content.GetBaseName(path), out var fromName) &&
            CaptureDateBounds.IsPlausible(fromName, today))
            return CaptureDate.Dated(fromName, CaptureDateSource.FileName);

        return CaptureDate.Undated();
    }

    private static DateOnly? ToDateOnly(DateTime? value) =>
        value is { } dt ? DateOnly.FromDateTime(dt) : null;

    private CaptureDate? ReadImageDate(FilePath path)
    {
        try
        {
            using var stream = _content.OpenRead(path);
            if (stream is null)
                return null;

            var directories = ImageMetadataReader.ReadMetadata(stream);
            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            if (subIfd is null)
                return null;

            // EXIF DateTimeOriginal to czas ścienny — bez konwersji UTC (świadomie).
            if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var original))
                return CaptureDate.Dated(DateOnly.FromDateTime(original), CaptureDateSource.ExifOriginal);

            if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeDigitized, out var digitized))
                return CaptureDate.Dated(DateOnly.FromDateTime(digitized), CaptureDateSource.ExifDigitized);

            return null;
        }
        catch
        {
            return null;
        }
    }

    private CaptureDate? ReadVideoDate(FilePath path)
    {
        try
        {
            using var stream = _content.OpenRead(path);
            if (stream is null)
                return null;

            var directories = ImageMetadataReader.ReadMetadata(stream);
            var header = directories.OfType<QuickTimeMovieHeaderDirectory>().FirstOrDefault();
            if (header is not null &&
                header.TryGetDateTime(QuickTimeMovieHeaderDirectory.TagCreated, out var created))
            {
                // Data QuickTime bywa w UTC (epoka 1904) — normalizacja do czasu lokalnego.
                var normalized = created.Kind == DateTimeKind.Utc ? created.ToLocalTime() : created;
                return CaptureDate.Dated(DateOnly.FromDateTime(normalized), CaptureDateSource.QuickTimeCreation);
            }

            return null;
        }
        catch
        {
            return null;
        }
    }
}
