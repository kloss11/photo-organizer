using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Domain.ValueObjects;

namespace PhotoOrganizer.Infrastructure.FileSystem;

/// <summary>Dostęp do zawartości pliku przez <c>System.IO</c> (Windows/macOS/Linux).</summary>
public sealed class FileSystemContentSource : IMediaContentSource
{
    public Stream? OpenRead(FilePath path)
    {
        try
        {
            return new FileStream(path.Value, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch
        {
            return null;
        }
    }

    public DateTime? GetLastWriteTime(FilePath path) => TryRead(() => File.GetLastWriteTime(path.Value));

    public DateTime? GetCreationTime(FilePath path) => TryRead(() => File.GetCreationTime(path.Value));

    public string GetBaseName(FilePath path) => Path.GetFileNameWithoutExtension(path.Value);

    private static DateTime? TryRead(Func<DateTime> read)
    {
        try
        {
            return read();
        }
        catch
        {
            return null;
        }
    }
}
