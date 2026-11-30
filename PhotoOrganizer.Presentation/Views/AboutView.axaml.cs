using System;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PhotoOrganizer.Presentation.Views;

/// <summary>
/// Zawartość ekranu „O programie" — na desktopie osadzona w oknie dialogowym,
/// na Androidzie w nakładce nad głównym widokiem.
/// </summary>
public partial class AboutView : UserControl
{
    public AboutView() => InitializeComponent();

    /// <summary>Użytkownik zamknął ekran — gospodarz (okno albo nakładka) decyduje, co z tym zrobić.</summary>
    public event EventHandler? CloseRequested;

    private void OnClose(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
