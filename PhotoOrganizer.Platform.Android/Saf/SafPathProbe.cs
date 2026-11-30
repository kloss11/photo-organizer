using PhotoOrganizer.Application.Abstractions;

namespace PhotoOrganizer.Platform.Android.Saf;

/// <summary>
/// Odpowiednik <c>IFileSystemProbe</c> dla drzewa SAF: „ścieżki" to adresy dokumentów budowane
/// z nazw wyświetlanych, więc łączymy je ukośnikiem, a istnienie sprawdzamy przez rozwiązanie dokumentu.
/// Pamięć masowa Androida jest nieczuła na wielkość liter — stąd komparator <c>OrdinalIgnoreCase</c>.
/// </summary>
public sealed class SafPathProbe : IFileSystemProbe
{
    private readonly SafDocumentTree _tree;

    public SafPathProbe(SafDocumentTree tree) => _tree = tree;

    public bool Exists(string absolutePath) => _tree.Resolve(absolutePath) is not null;

    public string Combine(string path1, string path2) => SafDocumentTree.Combine(path1, path2);

    public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
}
