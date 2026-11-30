using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Domain.Model;
using PhotoOrganizer.Infrastructure.FileSystem;

namespace PhotoOrganizer.Platform.Android.Saf;

/// <summary>
/// Enumeracja obszaru roboczego w drzewie SAF. Każdy folder to jedno zbiorcze zapytanie do dostawcy
/// dokumentów (kolumny id/nazwa/typ/rozmiar/data), co jest jedynym sensownym sposobem skanowania —
/// odpytywanie dokument po dokumencie jest na Androidzie nie do użycia wydajnościowo.
/// Klasyfikację, grupowanie i odczyt dat dziedziczymy z <see cref="MediaScannerBase"/>.
/// </summary>
public sealed class SafMediaScanner : MediaScannerBase
{
    private readonly SafDocumentTree _tree;

    public SafMediaScanner(SafDocumentTree tree, ICaptureDateReader dateReader, IFileSystemProbe fileSystem)
        : base(dateReader, fileSystem)
    {
        _tree = tree;
    }

    /// <summary>Odczyt metadanych buforuje dokument w pamięci — trzymamy niski limit równoległości.</summary>
    protected override int MaxParallelism => Math.Min(4, Environment.ProcessorCount);

    protected override IEnumerable<RawFile> EnumerateRaw(string root, ScanScope scope, CancellationToken ct)
    {
        _tree.UseRoot(root);

        var stack = new Stack<string>();
        stack.Push(_tree.RootPath);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var directory = stack.Pop();

            foreach (var (path, entry) in _tree.ListChildren(directory))
            {
                ct.ThrowIfCancellationRequested();

                if (!entry.IsDirectory)
                {
                    // Na Androidzie nie ma placeholderów chmury ani dowiązań symbolicznych.
                    yield return new RawFile(path, directory, entry.Name, entry.Size, IsOnlineOnly: false, IsSymlink: false);
                    continue;
                }

                if (scope != ScanScope.Recursive)
                    continue;

                if (string.Equals(entry.Name, MetadataDirectoryName, StringComparison.OrdinalIgnoreCase))
                    continue;

                stack.Push(path);
            }
        }
    }
}
