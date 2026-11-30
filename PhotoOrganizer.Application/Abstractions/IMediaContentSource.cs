using PhotoOrganizer.Domain.ValueObjects;

namespace PhotoOrganizer.Application.Abstractions;

/// <summary>
/// Dostęp do zawartości i sygnatur czasowych pojedynczego pliku — jedyne, czego potrzebuje czytnik dat.
/// Dzięki temu łańcuch fallbacku (EXIF → QuickTime → daty pliku → nazwa) jest wspólny dla systemu plików
/// (desktop) i dokumentów SAF (Android), gdzie „ścieżka" jest URI <c>content://…</c>.
/// Implementacja NIGDY nie rzuca — brak dostępu sygnalizuje przez <c>null</c>.
/// </summary>
public interface IMediaContentSource
{
    /// <summary>Strumień do odczytu metadanych (musi być przewijalny) albo <c>null</c>, gdy niedostępny.</summary>
    Stream? OpenRead(FilePath path);

    /// <summary>Data modyfikacji (czas lokalny) albo <c>null</c>, gdy nieznana.</summary>
    DateTime? GetLastWriteTime(FilePath path);

    /// <summary>Data utworzenia (czas lokalny) albo <c>null</c>, gdy system jej nie udostępnia.</summary>
    DateTime? GetCreationTime(FilePath path);

    /// <summary>Nazwa pliku bez rozszerzenia — źródło dla dat zakodowanych w nazwie.</summary>
    string GetBaseName(FilePath path);
}
