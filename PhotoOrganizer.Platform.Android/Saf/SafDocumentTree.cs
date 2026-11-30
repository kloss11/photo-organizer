using Android.Content;
using Android.Provider;
using AndroidUri = Android.Net.Uri;

namespace PhotoOrganizer.Platform.Android.Saf;

/// <summary>Pojedynczy dokument SAF w drzewie obszaru roboczego.</summary>
public sealed record SafEntry(string DocumentId, string Name, bool IsDirectory, long Size, long LastModifiedMs, int Flags);

/// <summary>
/// Widok drzewa dokumentów SAF udostępniony jako „ścieżki wirtualne".
///
/// Android nie daje aplikacji ścieżek w systemie plików — po wskazaniu folderu przez
/// <c>ACTION_OPEN_DOCUMENT_TREE</c> mamy URI drzewa i identyfikatory dokumentów. Reszta aplikacji
/// (planer, mover, undo) operuje jednak na tekstowych ścieżkach, więc każdy dokument dostaje tu
/// ścieżkę wirtualną w postaci <c>&lt;treeUri&gt;/Folder/Podfolder/plik.jpg</c> — budowaną z nazw
/// wyświetlanych. Klasa tłumaczy takie ścieżki na URI dokumentów (z pamięcią podręczną),
/// tworzy brakujące foldery i wykonuje operacje na dokumentach.
///
/// Klasa jest bezpieczna wątkowo — skaner czyta daty równolegle.
/// </summary>
public sealed class SafDocumentTree
{
    private readonly ContentResolver _resolver;
    private readonly object _gate = new();

    private readonly Dictionary<string, SafEntry> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _childrenByPath = new(StringComparer.OrdinalIgnoreCase);

    private AndroidUri? _treeUri;
    private string _rootPath = string.Empty;

    private static readonly string[] Projection =
    [
        DocumentsContract.Document.ColumnDocumentId,
        DocumentsContract.Document.ColumnDisplayName,
        DocumentsContract.Document.ColumnMimeType,
        DocumentsContract.Document.ColumnSize,
        DocumentsContract.Document.ColumnLastModified,
        DocumentsContract.Document.ColumnFlags
    ];

    public SafDocumentTree(ContentResolver resolver) => _resolver = resolver;

    /// <summary>Czy dana „ścieżka" jest w ogóle adresem dokumentu SAF.</summary>
    public static bool IsDocumentPath(string path) =>
        path.StartsWith("content://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Łączenie segmentów ścieżki wirtualnej (odpowiednik <c>Path.Combine</c>).</summary>
    public static string Combine(string parent, string name) =>
        string.IsNullOrEmpty(name) ? parent : $"{parent.TrimEnd('/')}/{name}";

    public static string GetParentPath(string path)
    {
        var trimmed = path.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash <= 0 ? trimmed : trimmed[..slash];
    }

    public static string GetName(string path)
    {
        var trimmed = path.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash < 0 ? trimmed : trimmed[(slash + 1)..];
    }

    /// <summary>Przestawia drzewo na wskazany obszar roboczy (URI drzewa z SAF).</summary>
    public void UseRoot(string workingArea)
    {
        var normalized = workingArea.TrimEnd('/');

        lock (_gate)
        {
            if (string.Equals(_rootPath, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            _byPath.Clear();
            _childrenByPath.Clear();

            var uri = AndroidUri.Parse(normalized)
                      ?? throw new InvalidOperationException($"Niepoprawne URI obszaru roboczego: {workingArea}");
            var rootId = DocumentsContract.GetTreeDocumentId(uri)
                         ?? throw new InvalidOperationException("URI nie jest drzewem dokumentów SAF.");

            // Utrwalenie zgody: bez tego dostęp do drzewa ginie po restarcie aplikacji,
            // a zapamiętany w ustawieniach folder roboczy przestałby działać.
            try
            {
                _resolver.TakePersistableUriPermission(
                    uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
            }
            catch
            {
                // Zgoda nienadająca się do utrwalenia (np. jednorazowa) — działamy w bieżącej sesji.
            }

            _treeUri = uri;
            _rootPath = normalized;
            _byPath[normalized] = new SafEntry(rootId, string.Empty, IsDirectory: true, 0, 0, 0);
        }
    }

    public string RootPath
    {
        get { lock (_gate) return _rootPath; }
    }

    /// <summary>URI dokumentu (do <c>ContentResolver</c>).</summary>
    public AndroidUri DocumentUri(SafEntry entry)
    {
        lock (_gate)
        {
            EnsureRoot();
            return DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, entry.DocumentId)!;
        }
    }

    /// <summary>Znajduje dokument pod ścieżką wirtualną albo <c>null</c>, gdy nie istnieje.</summary>
    public SafEntry? Resolve(string path)
    {
        var normalized = path.TrimEnd('/');

        lock (_gate)
        {
            EnsureRoot();

            if (_byPath.TryGetValue(normalized, out var cached))
                return cached;

            if (!normalized.StartsWith(_rootPath, StringComparison.OrdinalIgnoreCase))
                return null;
            if (normalized.Length == _rootPath.Length)
                return _byPath[_rootPath];

            var parentPath = GetParentPath(normalized);
            var parent = Resolve(parentPath);
            if (parent is null || !parent.IsDirectory)
                return null;

            ListChildrenLocked(parentPath, parent);
            return _byPath.TryGetValue(normalized, out var found) ? found : null;
        }
    }

    /// <summary>Dzieci katalogu — z pamięci podręcznej albo z jednego zbiorczego zapytania do dostawcy.</summary>
    public IReadOnlyList<(string Path, SafEntry Entry)> ListChildren(string directoryPath)
    {
        lock (_gate)
        {
            EnsureRoot();

            var parent = Resolve(directoryPath);
            if (parent is null || !parent.IsDirectory)
                return [];

            ListChildrenLocked(directoryPath.TrimEnd('/'), parent);

            return _childrenByPath[directoryPath.TrimEnd('/')]
                .Select(p => (p, _byPath[p]))
                .ToList();
        }
    }

    private void ListChildrenLocked(string directoryPath, SafEntry parent)
    {
        if (_childrenByPath.ContainsKey(directoryPath))
            return;

        var children = new List<string>();
        _childrenByPath[directoryPath] = children;

        var childrenUri = DocumentsContract.BuildChildDocumentsUriUsingTree(_treeUri!, parent.DocumentId)!;

        // Jedno zbiorcze zapytanie po wszystkich potrzebnych kolumnach — pojedyncze odpytywanie
        // dokument po dokumencie (DocumentFile.ListFiles) jest na dużych folderach nie do użycia.
        using var cursor = _resolver.Query(childrenUri, Projection, null, null, null);
        if (cursor is null)
            return;

        var idIndex = cursor.GetColumnIndex(DocumentsContract.Document.ColumnDocumentId);
        var nameIndex = cursor.GetColumnIndex(DocumentsContract.Document.ColumnDisplayName);
        var mimeIndex = cursor.GetColumnIndex(DocumentsContract.Document.ColumnMimeType);
        var sizeIndex = cursor.GetColumnIndex(DocumentsContract.Document.ColumnSize);
        var modifiedIndex = cursor.GetColumnIndex(DocumentsContract.Document.ColumnLastModified);
        var flagsIndex = cursor.GetColumnIndex(DocumentsContract.Document.ColumnFlags);

        while (cursor.MoveToNext())
        {
            var id = idIndex >= 0 ? cursor.GetString(idIndex) : null;
            var name = nameIndex >= 0 ? cursor.GetString(nameIndex) : null;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name))
                continue;

            var mime = mimeIndex >= 0 ? cursor.GetString(mimeIndex) : null;
            var isDirectory = string.Equals(mime, DocumentsContract.Document.MimeTypeDir, StringComparison.Ordinal);
            var size = sizeIndex >= 0 && !cursor.IsNull(sizeIndex) ? cursor.GetLong(sizeIndex) : 0L;
            var modified = modifiedIndex >= 0 && !cursor.IsNull(modifiedIndex) ? cursor.GetLong(modifiedIndex) : 0L;
            var flags = flagsIndex >= 0 && !cursor.IsNull(flagsIndex) ? cursor.GetInt(flagsIndex) : 0;

            var childPath = Combine(directoryPath, name);
            _byPath[childPath] = new SafEntry(id, name, isDirectory, size, modified, flags);
            children.Add(childPath);
        }
    }

    /// <summary>Tworzy brakujące foldery na ścieżce i zwraca dokument najgłębszego z nich.</summary>
    public SafEntry EnsureDirectory(string path, out IReadOnlyList<string> created)
    {
        var createdPaths = new List<string>();
        var entry = EnsureDirectoryCore(path.TrimEnd('/'), createdPaths);
        created = createdPaths;
        return entry;
    }

    private SafEntry EnsureDirectoryCore(string path, List<string> created)
    {
        lock (_gate)
        {
            EnsureRoot();

            var existing = Resolve(path);
            if (existing is { IsDirectory: true })
                return existing;
            if (existing is not null)
                throw new IOException($"Ścieżka „{path}” wskazuje plik, a nie folder.");

            if (string.Equals(path, _rootPath, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Nie można odtworzyć korzenia obszaru roboczego.");

            var parentPath = GetParentPath(path);
            var name = GetName(path);
            var parent = EnsureDirectoryCore(parentPath, created);

            var uri = DocumentsContract.CreateDocument(
                          _resolver,
                          DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, parent.DocumentId)!,
                          DocumentsContract.Document.MimeTypeDir,
                          name)
                      ?? throw new IOException($"Nie udało się utworzyć folderu „{name}”.");

            var entry = new SafEntry(
                DocumentsContract.GetDocumentId(uri)!, name, IsDirectory: true, 0, 0, 0);

            Register(parentPath, path, entry);
            created.Add(path);
            return entry;
        }
    }

    /// <summary>Tworzy pusty dokument w podanym folderze i zwraca jego wpis.</summary>
    public SafEntry CreateFile(string directoryPath, string name, string mimeType)
    {
        lock (_gate)
        {
            EnsureRoot();

            var parent = Resolve(directoryPath)
                         ?? throw new IOException($"Folder „{directoryPath}” nie istnieje.");

            var uri = DocumentsContract.CreateDocument(
                          _resolver,
                          DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, parent.DocumentId)!,
                          mimeType,
                          name)
                      ?? throw new IOException($"Nie udało się utworzyć pliku „{name}”.");

            // Dostawca mógł nadać inną nazwę (np. przy kolizji) — bierzemy tę faktyczną.
            var actualName = QueryDisplayName(uri) ?? name;
            var entry = new SafEntry(DocumentsContract.GetDocumentId(uri)!, actualName, IsDirectory: false, 0, 0, 0);

            Register(directoryPath.TrimEnd('/'), Combine(directoryPath, actualName), entry);
            return entry;
        }
    }

    /// <summary>Przenosi dokument do innego folderu (bez zmiany nazwy). Zwraca nowy wpis.</summary>
    public SafEntry MoveTo(string sourcePath, string targetDirectoryPath)
    {
        lock (_gate)
        {
            EnsureRoot();

            var source = Resolve(sourcePath) ?? throw new IOException("Dokument źródłowy zniknął.");
            var sourceParent = Resolve(GetParentPath(sourcePath))
                               ?? throw new IOException("Folder źródłowy zniknął.");
            var targetParent = Resolve(targetDirectoryPath)
                               ?? throw new IOException("Folder docelowy nie istnieje.");

            var moved = DocumentsContract.MoveDocument(
                            _resolver,
                            DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, source.DocumentId)!,
                            DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, sourceParent.DocumentId)!,
                            DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, targetParent.DocumentId)!)
                        ?? throw new IOException("Dostawca odmówił przeniesienia dokumentu.");

            Forget(sourcePath);

            var targetPath = Combine(targetDirectoryPath, source.Name);
            var entry = ReadEntry(moved, source.Name);
            Register(targetDirectoryPath.TrimEnd('/'), targetPath, entry);
            return entry;
        }
    }

    /// <summary>Czy dokument deklaruje wsparcie dla przenoszenia po stronie dostawcy.</summary>
    public static bool SupportsMove(SafEntry entry) =>
        (entry.Flags & (int)DocumentContractFlags.SupportsMove) != 0;

    public Stream? OpenRead(SafEntry entry)
    {
        var uri = DocumentUri(entry);
        try
        {
            return _resolver.OpenInputStream(uri);
        }
        catch
        {
            return null;
        }
    }

    public Stream? OpenWrite(SafEntry entry)
    {
        var uri = DocumentUri(entry);
        try
        {
            return _resolver.OpenOutputStream(uri, "wt");
        }
        catch
        {
            return null;
        }
    }

    public bool Delete(string path)
    {
        lock (_gate)
        {
            EnsureRoot();

            var entry = Resolve(path);
            if (entry is null)
                return false;

            var deleted = DocumentsContract.DeleteDocument(
                _resolver, DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, entry.DocumentId)!);

            if (deleted)
                Forget(path);

            return deleted;
        }
    }

    /// <summary>Świeży odczyt rozmiaru i daty modyfikacji (po zapisie/przeniesieniu).</summary>
    public SafEntry Refresh(string path)
    {
        lock (_gate)
        {
            var entry = Resolve(path) ?? throw new IOException($"Dokument „{path}” nie istnieje.");
            var refreshed = ReadEntry(DocumentsContract.BuildDocumentUriUsingTree(_treeUri!, entry.DocumentId)!, entry.Name);
            _byPath[path.TrimEnd('/')] = refreshed;
            return refreshed;
        }
    }

    private SafEntry ReadEntry(AndroidUri documentUri, string fallbackName)
    {
        using var cursor = _resolver.Query(documentUri, Projection, null, null, null);
        if (cursor is null || !cursor.MoveToFirst())
            return new SafEntry(DocumentsContract.GetDocumentId(documentUri)!, fallbackName, false, 0, 0, 0);

        string? Read(string column)
        {
            var index = cursor.GetColumnIndex(column);
            return index >= 0 && !cursor.IsNull(index) ? cursor.GetString(index) : null;
        }

        long ReadLong(string column)
        {
            var index = cursor.GetColumnIndex(column);
            return index >= 0 && !cursor.IsNull(index) ? cursor.GetLong(index) : 0L;
        }

        int ReadInt(string column)
        {
            var index = cursor.GetColumnIndex(column);
            return index >= 0 && !cursor.IsNull(index) ? cursor.GetInt(index) : 0;
        }

        var mime = Read(DocumentsContract.Document.ColumnMimeType);
        return new SafEntry(
            Read(DocumentsContract.Document.ColumnDocumentId) ?? DocumentsContract.GetDocumentId(documentUri)!,
            Read(DocumentsContract.Document.ColumnDisplayName) ?? fallbackName,
            string.Equals(mime, DocumentsContract.Document.MimeTypeDir, StringComparison.Ordinal),
            ReadLong(DocumentsContract.Document.ColumnSize),
            ReadLong(DocumentsContract.Document.ColumnLastModified),
            ReadInt(DocumentsContract.Document.ColumnFlags));
    }

    private string? QueryDisplayName(AndroidUri documentUri)
    {
        using var cursor = _resolver.Query(
            documentUri, [DocumentsContract.Document.ColumnDisplayName], null, null, null);
        return cursor is not null && cursor.MoveToFirst() && !cursor.IsNull(0) ? cursor.GetString(0) : null;
    }

    private void Register(string parentPath, string path, SafEntry entry)
    {
        _byPath[path] = entry;
        if (_childrenByPath.TryGetValue(parentPath, out var siblings) && !siblings.Contains(path))
            siblings.Add(path);
    }

    private void Forget(string path)
    {
        var normalized = path.TrimEnd('/');
        _byPath.Remove(normalized);
        _childrenByPath.Remove(normalized);

        var parentPath = GetParentPath(normalized);
        if (_childrenByPath.TryGetValue(parentPath, out var siblings))
            siblings.Remove(normalized);
    }

    private void EnsureRoot()
    {
        if (_treeUri is null)
            throw new InvalidOperationException("Nie wskazano obszaru roboczego (UseRoot).");
    }
}
