using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Domain.ValueObjects;

namespace PhotoOrganizer.Platform.Android.Saf;

/// <summary>
/// Zawartość dokumentu SAF dla czytnika dat.
///
/// Strumienie z <c>ContentResolver</c> nie są przewijalne, a MetadataExtractor tego wymaga, więc
/// początek dokumentu trafia do bufora w pamięci. Bufor jest ograniczony (<see cref="MaxBufferedBytes"/>):
/// EXIF obrazu leży na samym początku pliku, a w nagraniach z aparatu atom <c>moov</c> zwykle też.
/// Gdy metadanych nie da się odczytać (plik większy niż bufor albo <c>moov</c> na końcu),
/// czytnik dat schodzi na kolejne źródło z łańcucha — datę modyfikacji dokumentu.
/// </summary>
public sealed class SafContentSource : IMediaContentSource
{
    /// <summary>Górny limit buforowania jednego dokumentu (16 MiB).</summary>
    public const int MaxBufferedBytes = 16 * 1024 * 1024;

    private readonly SafDocumentTree _tree;

    public SafContentSource(SafDocumentTree tree) => _tree = tree;

    public Stream? OpenRead(FilePath path)
    {
        try
        {
            var entry = _tree.Resolve(path.Value);
            if (entry is null || entry.IsDirectory)
                return null;

            using var input = _tree.OpenRead(entry);
            if (input is null)
                return null;

            var capacity = entry.Size > 0 && entry.Size < MaxBufferedBytes ? (int)entry.Size : MaxBufferedBytes;
            var buffer = new MemoryStream(capacity);
            CopyAtMost(input, buffer, MaxBufferedBytes);
            buffer.Position = 0;
            return buffer;
        }
        catch
        {
            return null;
        }
    }

    public DateTime? GetLastWriteTime(FilePath path)
    {
        var entry = _tree.Resolve(path.Value);
        if (entry is null || entry.LastModifiedMs <= 0)
            return null;

        return DateTimeOffset.FromUnixTimeMilliseconds(entry.LastModifiedMs).ToLocalTime().DateTime;
    }

    /// <summary>SAF nie udostępnia daty utworzenia dokumentu.</summary>
    public DateTime? GetCreationTime(FilePath path) => null;

    public string GetBaseName(FilePath path)
    {
        var name = _tree.Resolve(path.Value)?.Name ?? SafDocumentTree.GetName(path.Value);
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? name : name[..dot];
    }

    private static void CopyAtMost(Stream source, Stream destination, int maxBytes)
    {
        var buffer = new byte[81920];
        var remaining = maxBytes;

        while (remaining > 0)
        {
            var read = source.Read(buffer, 0, Math.Min(buffer.Length, remaining));
            if (read <= 0)
                return;

            destination.Write(buffer, 0, read);
            remaining -= read;
        }
    }
}
