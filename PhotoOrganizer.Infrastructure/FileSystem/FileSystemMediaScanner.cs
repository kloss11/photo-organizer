using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Domain.Model;

namespace PhotoOrganizer.Infrastructure.FileSystem;

/// <summary>
/// Enumeracja obszaru roboczego na zwykłym systemie plików: schodzi wg <see cref="ScanScope"/>,
/// pomija katalog metadanych narzędzia i dowiązania katalogów, wykrywa placeholdery chmury
/// oraz linki symboliczne. Klasyfikację, grupowanie i odczyt dat robi <see cref="MediaScannerBase"/>.
/// </summary>
public sealed class FileSystemMediaScanner : MediaScannerBase
{
    private const int FileAttributeRecallOnOpen = 0x00040000;
    private const int FileAttributeRecallOnDataAccess = 0x00400000;

    public FileSystemMediaScanner(ICaptureDateReader dateReader, IFileSystemProbe fileSystem)
        : base(dateReader, fileSystem)
    {
    }

    protected override IEnumerable<RawFile> EnumerateRaw(string root, ScanScope scope, CancellationToken ct)
    {
        foreach (var path in EnumerateFiles(root, scope, ct))
        {
            if (!TryReadAttributes(path, out var size, out var isOnlineOnly, out var isSymlink))
                continue;

            yield return new RawFile(
                path,
                Path.GetDirectoryName(path) ?? root,
                Path.GetFileName(path),
                size,
                isOnlineOnly,
                isSymlink);
        }
    }

    private static IEnumerable<string> EnumerateFiles(string root, ScanScope scope, CancellationToken ct)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var directory = stack.Pop();

            foreach (var file in SafeEnumerate(() => System.IO.Directory.EnumerateFiles(directory)))
                yield return file;

            if (scope != ScanScope.Recursive)
                continue;

            foreach (var sub in SafeEnumerate(() => System.IO.Directory.EnumerateDirectories(directory)))
            {
                var name = Path.GetFileName(sub);
                if (string.Equals(name, MetadataDirectoryName, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Nie wchodzimy w dowiązania katalogów (ochrona przed pętlą / ucieczką poza obszar).
                try
                {
                    if (new DirectoryInfo(sub).LinkTarget is not null)
                        continue;
                }
                catch
                {
                    continue;
                }

                stack.Push(sub);
            }
        }
    }

    private static IEnumerable<string> SafeEnumerate(Func<IEnumerable<string>> enumerate)
    {
        // Katalogi bez dostępu / znikające w trakcie skanu pomijamy zamiast przerywać cały skan.
        IEnumerable<string> items;
        try
        {
            items = enumerate().ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return [];
        }

        return items;
    }

    private static bool TryReadAttributes(string path, out long size, out bool isOnlineOnly, out bool isSymlink)
    {
        size = 0;
        isOnlineOnly = false;
        isSymlink = false;

        try
        {
            var info = new FileInfo(path);
            var attributes = info.Attributes;
            var raw = (int)attributes;

            isOnlineOnly = attributes.HasFlag(FileAttributes.Offline)
                           || (raw & FileAttributeRecallOnDataAccess) != 0
                           || (raw & FileAttributeRecallOnOpen) != 0;

            // Prawdziwy symlink ma LinkTarget; placeholder chmury to reparse point BEZ LinkTarget.
            isSymlink = info.LinkTarget is not null;
            size = info.Length; // Dla placeholderów zwraca rozmiar logiczny bez pobierania.
            return true;
        }
        catch
        {
            return false;
        }
    }
}
