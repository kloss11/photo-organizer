using Android.Webkit;
using PhotoOrganizer.Application.Abstractions;
using PhotoOrganizer.Domain.Model;
using PhotoOrganizer.Domain.ValueObjects;
using PhotoOrganizer.Infrastructure.FileSystem;

namespace PhotoOrganizer.Platform.Android.Saf;

/// <summary>
/// Przenoszenie i cofanie w drzewie SAF — ten sam kontrakt bezpieczeństwa co na desktopie:
/// <list type="bullet">
/// <item>nigdy nie nadpisuje bez uprzedniej kopii zapasowej (odwracalność trybu Overwrite),</item>
/// <item>gdy dostawca nie wspiera <c>MoveDocument</c>: kopiuj → zweryfikuj rozmiar → dopiero usuń źródło,</item>
/// <item>wpis do logu cofania powstaje DOPIERO po udanym ruchu,</item>
/// <item>identyczne pliki (rozmiar + zawartość) są pomijane niezależnie od polityki,</item>
/// <item>anulowanie przerywa czysto między plikami.</item>
/// </list>
/// </summary>
public sealed class SafFileMover : IFileMover
{
    private readonly SafDocumentTree _tree;

    public SafFileMover(SafDocumentTree tree) => _tree = tree;

    public Task<IReadOnlyList<MoveResult>> MoveAsync(
        OrganizePlan plan,
        IUndoSession session,
        IProgress<MoveProgress>? progress = null,
        CancellationToken ct = default)
        => MoveCoreAsync(plan, session, progress, ct);

    private async Task<IReadOnlyList<MoveResult>> MoveCoreAsync(
        OrganizePlan plan,
        IUndoSession session,
        IProgress<MoveProgress>? progress,
        CancellationToken ct)
    {
        _tree.UseRoot(plan.WorkingArea.Value);

        var results = new List<MoveResult>(plan.Moves.Count);
        var createdFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = plan.ActionableCount;
        var processed = 0;

        var backupDir = SafDocumentTree.Combine(
            SafDocumentTree.Combine(
                SafDocumentTree.Combine(_tree.RootPath, MediaScannerBase.MetadataDirectoryName), "backup"),
            session.RunId.ToString("N"));

        foreach (var move in plan.Moves)
        {
            if (ct.IsCancellationRequested)
                break; // Czyste przerwanie: zwracamy dotychczasowe wyniki (undo obejmie to, co przeniesiono).

            if (!move.IsActionable)
            {
                results.Add(MoveResult.Skipped(move, move.Reason));
                continue;
            }

            progress?.Report(new MoveProgress(processed, total, move.Source.FileName));

            try
            {
                results.Add(await ExecuteMoveAsync(move, session, createdFolders, backupDir, ct).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                results.Add(MoveResult.Failed(move, ex.Message));
            }

            processed++;
        }

        progress?.Report(new MoveProgress(processed, total, null));
        return results;
    }

    private async Task<MoveResult> ExecuteMoveAsync(
        PlannedMove move,
        IUndoSession session,
        HashSet<string> createdFolders,
        string backupDir,
        CancellationToken ct)
    {
        var sourcePath = move.Source.Path.Value;
        var targetPath = move.TargetPath.Value;

        var source = _tree.Resolve(sourcePath);
        if (source is null || source.IsDirectory)
            return MoveResult.Failed(move, "Plik źródłowy zniknął przed przeniesieniem.");

        string? backupPath = null;
        var existingTarget = _tree.Resolve(targetPath);

        if (existingTarget is not null)
        {
            // Identyczny plik docelowy — przenoszenie duplikatu nic nie wnosi.
            if (DocumentsAreIdentical(source, existingTarget))
                return MoveResult.Skipped(move, "Plik docelowy jest identyczny (rozmiar + zawartość).");

            if (move.Disposition == MoveDisposition.WillMove)
                return MoveResult.Skipped(move, "Kolizja nazwy wykryta w trakcie wykonania.");

            // WillOverwrite: zabezpiecz istniejący plik przed nadpisaniem (odwracalność).
            backupPath = BackupExistingTarget(targetPath, backupDir, createdFolders);
        }

        var targetDirectory = SafDocumentTree.GetParentPath(targetPath);
        await EnsureDirectoryAsync(targetDirectory, session, createdFolders, ct).ConfigureAwait(false);

        var finalPath = MoveDocument(sourcePath, targetDirectory, source);

        // Zapis do logu cofania DOPIERO po sukcesie; tożsamość = rozmiar + czas modyfikacji dokumentu w celu.
        var moved = _tree.Refresh(finalPath);
        FilePath.TryCreate(finalPath, out var movedTo);
        FilePath.TryCreate(sourcePath, out var originalPath);
        await session.RecordMovedAsync(
            new UndoEntry(movedTo, originalPath, moved.Size, ToUtc(moved.LastModifiedMs), backupPath), ct)
            .ConfigureAwait(false);

        return MoveResult.Moved(move);
    }

    public Task<IReadOnlyList<MoveResult>> UndoAsync(
        UndoLog log,
        IProgress<MoveProgress>? progress = null,
        CancellationToken ct = default)
    {
        _tree.UseRoot(log.WorkingArea.Value);

        var results = new List<MoveResult>(log.Entries.Count);
        var total = log.Entries.Count;
        var processed = 0;

        // Odwrotna kolejność — wycofujemy od ostatniego ruchu.
        for (var i = log.Entries.Count - 1; i >= 0; i--)
        {
            if (ct.IsCancellationRequested)
                break;

            var entry = log.Entries[i];
            progress?.Report(new MoveProgress(processed, total, SafDocumentTree.GetName(entry.MovedTo.Value)));
            processed++;

            var plannedBack = ToPlannedMove(entry);

            try
            {
                results.Add(UndoOne(entry, plannedBack));
            }
            catch (Exception ex)
            {
                results.Add(MoveResult.Failed(plannedBack, ex.Message));
            }
        }

        CleanupCreatedFolders(log.CreatedFolders);
        progress?.Report(new MoveProgress(processed, total, null));
        return Task.FromResult<IReadOnlyList<MoveResult>>(results);
    }

    private MoveResult UndoOne(UndoEntry entry, PlannedMove plannedBack)
    {
        var currentPath = entry.MovedTo.Value;
        var originalPath = entry.OriginalPath.Value;

        var current = _tree.Resolve(currentPath);
        if (current is null)
            return MoveResult.Skipped(plannedBack, "Plik do cofnięcia już nie istnieje w miejscu docelowym.");

        // Tożsamość: nie przenoś z powrotem pliku, który został po operacji podmieniony.
        var fresh = _tree.Refresh(currentPath);
        if (fresh.Size != entry.Size || ToUtc(fresh.LastModifiedMs) != entry.LastWriteUtc)
            return MoveResult.Skipped(plannedBack, "Plik został zmodyfikowany po operacji — pomijam (konflikt).");

        if (_tree.Resolve(originalPath) is not null)
            return MoveResult.Skipped(plannedBack, "Ścieżka źródłowa jest zajęta — pomijam (konflikt).");

        var originalDirectory = SafDocumentTree.GetParentPath(originalPath);
        _tree.EnsureDirectory(originalDirectory, out _);
        MoveDocument(currentPath, originalDirectory, fresh);

        // Odtwórz plik nadpisany (tryb Overwrite): kopia zapasowa wraca na miejsce docelowe.
        if (entry.BackupOfOverwritten is { } backup && _tree.Resolve(backup) is { } backupEntry)
            MoveDocument(backup, SafDocumentTree.GetParentPath(currentPath), backupEntry);

        return MoveResult.Moved(plannedBack);
    }

    private void CleanupCreatedFolders(IReadOnlyList<string> createdFolders)
    {
        // Usuwamy tylko foldery utworzone przez narzędzie i tylko gdy są puste; najgłębsze najpierw.
        foreach (var folder in createdFolders.OrderByDescending(f => f.Length))
        {
            try
            {
                if (_tree.Resolve(folder) is { IsDirectory: true } && _tree.ListChildren(folder).Count == 0)
                    _tree.Delete(folder);
            }
            catch
            {
                // brak uprawnień / wyścig — pomijamy
            }
        }
    }

    private async Task EnsureDirectoryAsync(
        string targetDirectory,
        IUndoSession session,
        HashSet<string> createdFolders,
        CancellationToken ct)
    {
        _tree.EnsureDirectory(targetDirectory, out var created);

        foreach (var directory in created)
        {
            if (createdFolders.Add(directory))
                await session.RecordCreatedFolderAsync(directory, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Przenosi dokument do folderu docelowego i zwraca jego finalną ścieżkę wirtualną.</summary>
    private string MoveDocument(string sourcePath, string targetDirectory, SafEntry source)
    {
        if (SafDocumentTree.SupportsMove(source))
        {
            var moved = _tree.MoveTo(sourcePath, targetDirectory);
            return SafDocumentTree.Combine(targetDirectory, moved.Name);
        }

        // Dostawca bez wsparcia dla MoveDocument: kopiuj → zweryfikuj rozmiar → dopiero usuń źródło.
        var created = _tree.CreateFile(targetDirectory, source.Name, GuessMimeType(source.Name));
        var createdPath = SafDocumentTree.Combine(targetDirectory, created.Name);

        try
        {
            using var input = _tree.OpenRead(source)
                              ?? throw new IOException("Nie udało się otworzyć pliku źródłowego.");
            using var output = _tree.OpenWrite(created)
                               ?? throw new IOException("Nie udało się otworzyć pliku docelowego do zapisu.");
            input.CopyTo(output);
        }
        catch
        {
            _tree.Delete(createdPath);
            throw;
        }

        var refreshed = _tree.Refresh(createdPath);
        if (refreshed.Size != source.Size)
        {
            _tree.Delete(createdPath);
            throw new IOException("Kopia dokumentu jest niekompletna — źródło zachowane.");
        }

        _tree.Delete(sourcePath);
        return createdPath;
    }

    private string BackupExistingTarget(string targetPath, string backupDir, HashSet<string> createdFolders)
    {
        _tree.EnsureDirectory(backupDir, out var created);
        foreach (var directory in created)
            createdFolders.Add(directory);

        // Kopia zapasowa: przenosimy istniejący plik do katalogu backupu, zwalniając ścieżkę docelową.
        var backup = _tree.MoveTo(targetPath, backupDir);
        return SafDocumentTree.Combine(backupDir, backup.Name);
    }

    private bool DocumentsAreIdentical(SafEntry a, SafEntry b)
    {
        if (a.Size != b.Size)
            return false;

        const int bufferSize = 64 * 1024;
        using var streamA = _tree.OpenRead(a);
        using var streamB = _tree.OpenRead(b);
        if (streamA is null || streamB is null)
            return false;

        Span<byte> bufferA = new byte[bufferSize];
        Span<byte> bufferB = new byte[bufferSize];

        int readA;
        while ((readA = streamA.ReadAtLeast(bufferA, bufferSize, throwOnEndOfStream: false)) > 0)
        {
            var readB = streamB.ReadAtLeast(bufferB, readA, throwOnEndOfStream: false);
            if (readA != readB || !bufferA[..readA].SequenceEqual(bufferB[..readB]))
                return false;
        }

        return true;
    }

    private static DateTime ToUtc(long unixMilliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds).UtcDateTime;

    private static string GuessMimeType(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        if (dot <= 0 || dot == fileName.Length - 1)
            return "application/octet-stream";

        var extension = fileName[(dot + 1)..].ToLowerInvariant();
        return MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension) ?? "application/octet-stream";
    }

    private static PlannedMove ToPlannedMove(UndoEntry entry)
    {
        FilePath.TryCreate(entry.MovedTo.Value, out var current);
        var dummy = new MediaFile(current, SafDocumentTree.GetName(entry.MovedTo.Value), string.Empty, string.Empty,
            MediaKind.Image, entry.Size, CaptureDate.Undated(), false, false);
        FilePath.TryCreate(entry.OriginalPath.Value, out var back);
        return new PlannedMove(dummy, back, string.Empty, MoveDisposition.WillMove, Guid.Empty);
    }
}
