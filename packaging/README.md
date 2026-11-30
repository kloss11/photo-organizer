# Pakowanie PhotoOrganizer

Skrypty budują **self-contained, jednoplikowe** artefakty (bez potrzeby instalacji .NET u użytkownika).
Natywne biblioteki Avalonii/Skia są dołączane do artefaktu (`IncludeNativeLibrariesForSelfExtract`).

| Platforma | Skrypt | Artefakt | Status |
|---|---|---|---|
| Windows | `windows/build-windows.ps1` | `bin/publish/win-x64/PhotoOrganizer.App.exe` | ✅ zbudowany i uruchomiony |
| Linux | `linux/build-linux.sh` | AppDir → AppImage | ✅ publikacja zweryfikowana (cross-build); AppImage buduj na Linux |
| macOS | `macos/build-macos.sh` | `PhotoOrganizer.app` (+ podpis/notaryzacja) | ✅ publikacja zweryfikowana (cross-build); bundle/podpis rób na macOS |
| Android | `.github/workflows/release.yml` (job `android`) | podpisany `.aab` (Google Play) + `.apk` (sideload) | budowane w CI — lokalnie wymaga workloadu `android` + JDK 17 |

## Android
Projekty `net10.0-android` są w osobnej solucji **`PhotoOrganizer.Android.slnx`**, żeby główna
`PhotoOrganizer.slnx` budowała się bez instalowania workloadu. Lokalnie:
```bash
dotnet workload install android
dotnet build PhotoOrganizer.Android.slnx -c Release
```
Podpisywanie i publikacja na tor **internal** w Google Play dzieją się w CI — sekrety opisane
w nagłówku joba `android` w `release.yml`. Pierwsze wydanie w Play Console trzeba wgrać ręcznie.

## Windows
```powershell
pwsh packaging/windows/build-windows.ps1
```
Opcjonalnie zapakuj katalog w instalator (NSIS/Inno) lub użyj Avalonia **Parcel**.

## Linux (uruchom na Linux)
```bash
bash packaging/linux/build-linux.sh
appimagetool bin/appdir/PhotoOrganizer.AppDir bin/PhotoOrganizer-x86_64.AppImage
```
- Preferuj **AppImage** (mniej piaskownicy niż Flatpak).

## macOS (uruchom na macOS)
```bash
bash packaging/macos/build-macos.sh osx-arm64   # lub osx-x64
```
Następnie **podpis (hardened runtime, bez App Sandbox)** i **notaryzacja** — komendy wypisuje skrypt.
- `entitlements.plist`: `allow-jit` / `allow-unsigned-executable-memory` (wymagane przez runtime .NET).
- Aplikacja nie wymaga od użytkownika żadnych dodatkowych uprawnień systemowych.

## Uwaga o macierzy funkcji
Aplikacja działa identycznie na wszystkich platformach: wskazanie folderu (przycisk lub drag&drop),
a następnie podgląd → zastosuj → cofnij.
