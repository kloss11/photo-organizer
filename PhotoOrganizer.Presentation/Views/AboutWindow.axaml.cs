using Avalonia.Controls;

namespace PhotoOrganizer.Presentation.Views;

/// <summary>Desktopowe okno dialogowe „O programie" — obudowa na <see cref="AboutView"/>.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        AboutContent.CloseRequested += (_, _) => Close();
    }
}
