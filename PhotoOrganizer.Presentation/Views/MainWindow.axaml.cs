using Avalonia.Controls;

namespace PhotoOrganizer.Presentation.Views;

/// <summary>
/// Okno desktopowe — cienka obudowa na <see cref="MainView"/> (rozmiary, tytuł, ikona).
/// Cała logika widoku mieszka w <see cref="MainView"/>, współdzielonym z Androidem.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();
}
