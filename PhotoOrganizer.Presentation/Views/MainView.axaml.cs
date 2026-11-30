using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PhotoOrganizer.Presentation.Localization;
using PhotoOrganizer.Presentation.ViewModels;

namespace PhotoOrganizer.Presentation.Views;

/// <summary>
/// Główny widok aplikacji — wspólny dla okna desktopowego i pojedynczego widoku na Androidzie.
/// </summary>
public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();

        // Drag&drop folderu — na desktopie; na Androidzie zdarzenia po prostu nie przychodzą.
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        AboutPanel.CloseRequested += (_, _) => AboutOverlay.IsVisible = false;
    }

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is MainViewModel vm)
            await vm.InitializeAsync();
    }

    private async void OnPickFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var top = TopLevel.GetTopLevel(this);
        if (top is null)
            return;

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Localizer.Instance["Section_WorkingArea"],
            AllowMultiple = false
        });

        var folder = folders.FirstOrDefault();
        if (folder is null)
            return;

        // Desktop zwraca zwykłą ścieżkę; Android (SAF) tylko URI `content://…`, dla którego
        // TryGetLocalPath() jest null — wtedy adresem obszaru roboczego jest samo URI.
        var path = folder.TryGetLocalPath() ?? folder.Path.ToString();
        if (!string.IsNullOrWhiteSpace(path))
            vm.SetWorkingArea(path);
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var path = e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
            return;

        // Upuszczono plik → bierzemy jego folder; upuszczono folder → jego samego.
        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(folder))
            vm.SetWorkingArea(folder);
    }

    private void OnAbout(object? sender, RoutedEventArgs e)
    {
        // Desktop ma okna dialogowe; Android nie — tam pokazujemy nakładkę nad widokiem.
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            var about = new AboutWindow { DataContext = DataContext };
            _ = about.ShowDialog(owner);
            return;
        }

        AboutOverlay.IsVisible = true;
    }
}
