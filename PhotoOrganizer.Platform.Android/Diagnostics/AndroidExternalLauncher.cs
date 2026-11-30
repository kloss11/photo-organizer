using Android.Content;
using PhotoOrganizer.Application.Abstractions;
using AndroidUri = Android.Net.Uri;

namespace PhotoOrganizer.Platform.Android.Diagnostics;

/// <summary>
/// Otwieranie odnośników na Androidzie. Folder logów jest w prywatnym katalogu aplikacji —
/// żaden zewnętrzny menedżer plików go nie otworzy, więc ta akcja jest tu świadomie pusta
/// (ekran „O programie" pokazuje samą ścieżkę).
/// </summary>
public sealed class AndroidExternalLauncher : IExternalLauncher
{
    private readonly Context _context;

    public AndroidExternalLauncher(Context context) => _context = context;

    public void OpenUrl(string url)
    {
        try
        {
            var intent = new Intent(Intent.ActionView, AndroidUri.Parse(url));
            intent.AddFlags(ActivityFlags.NewTask);
            _context.StartActivity(intent);
        }
        catch
        {
            // Brak przeglądarki / zablokowany intent — nie przerywamy pracy aplikacji.
        }
    }

    public void OpenFolder(string path)
    {
        // Prywatny katalog aplikacji nie jest dostępny dla zewnętrznych aplikacji — brak akcji.
    }
}
