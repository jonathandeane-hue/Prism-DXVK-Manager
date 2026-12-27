# Prism DXVK Manager

A Windows desktop prototype for discovering older Direct3D games and managing
per-game DXVK files. The application is written in C# and WPF using .NET 10.

## Using Prism

1. Open Game library and select Scan games. Steam libraries and GOG
   installations are discovered automatically. Use Add folder for other
   games or libraries.
2. Select an executable and review its detected API, architecture and folder.
3. Open DXVK releases and select Get latest release. Prism downloads the
   stable archive from the upstream GitHub release and checks its SHA-256
   digest when GitHub supplies one.
4. Close the game, then select Install DXVK and review the target folder
   and DLL names. Existing files are backed up before the install.
5. Use Restore previous files to undo an installation. Prism refuses to
   overwrite files that have changed since installation.

The release page shows Vulkan devices reported by the installed loader. This
check does not certify that a particular DXVK release or game is compatible.

## Limitations

- DXVK is primarily developed for Wine. Windows use is unofficial and may
  cause games to fail or perform worse. Test one game at a time.
- The scanner examines static executable imports. Games that load Direct3D
  dynamically can be missed, and multiple executables may belong to one game.
  Scan depth is limited. Direct3D 12 is outside the scope of this prototype.
- Anti-cheat indicators are checked heuristically. A missing warning does not
  establish that a game is safe to modify. Avoid modifying multiplayer or
  protected games and follow the publisher's rules.
- Prism writes DLLs only beside the selected executable. It does not replace
  Windows system DLLs or request administrator access. Protected game folders
  may reject writes.
- Backups, logs and cached releases are stored under
  %LOCALAPPDATA%\PrismDxvkManager. Keep this directory until you have restored
  any installations you wish to remove.

## Build and test

Install the .NET 10 SDK, then run these commands from the parent directory.

~~~powershell
dotnet build .\DxvkManager\DxvkManager.csproj -c Release
dotnet run --project .\DxvkManager.Tests\DxvkManager.Tests.csproj -c Release
dotnet run --project .\DxvkManager.Tests\DxvkManager.Tests.csproj -c Release -- --network
dotnet publish .\DxvkManager\DxvkManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
~~~

The tests use temporary folders. The optional network test downloads and
extracts an upstream release into a temporary test folder.

DXVK is maintained at https://github.com/doitsujin/dxvk. Prism does not bundle
DXVK binaries.
