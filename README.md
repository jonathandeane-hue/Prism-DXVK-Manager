<p align="center">
  <img src="assets/prism-mark.svg" width="82" alt="Prism lightning mark">
</p>

<h1 align="center">Prism DXVK Manager</h1>

<p align="center">A Windows desktop toolkit for discovering classic Direct3D games and managing per-game DXVK files.</p>

![Prism game library with illustrative sample games](assets/library-preview.png)

## Get started

1. Download the Windows x64 ZIP from the [latest release](https://github.com/jonathandeane-hue/Prism-DXVK-Manager/releases/latest).
2. Extract the ZIP and run **PrismDxvkManager.exe**.
3. Choose **Scan games** or **Add folder** to discover candidates.
4. Open **DXVK releases** and select **Get latest release**.
5. Select a single-player game, review the detected executable and folder, then choose **Install DXVK**.
6. Use **Restore previous files** to undo the installation.

The release is self-contained and does not require a separate .NET install.
The executable is unsigned. Check the published SHA-256 checksum before running it.

## Features

- Steam and GOG library discovery, plus custom folders
- Static Direct3D 8, 9, 10 and 11 import detection and x86/x64 identification
- Vulkan device reporting
- Official upstream DXVK release downloads with digest verification when available
- Per-game DLL deployment, backups and restoration
- Activity log and anti-cheat indicator warnings

## Compatibility and safety

DXVK is primarily developed for Wine. Its Windows use is unofficial and game
compatibility can vary. Start with a single-player game and keep a backup.
The scanner can miss dynamically loaded APIs and anti-cheat software. Avoid
modifying multiplayer or protected games and follow each publisher's rules.
Direct3D 12 is outside the scope of this prototype.

Prism writes only beside the selected executable. It does not replace Windows
system DLLs or request administrator access. Restore refuses to overwrite files
that changed after installation. Keep the Prism data folder in
%LOCALAPPDATA%\PrismDxvkManager until you have restored any managed games.

## Build from source

Install the .NET 10 SDK on Windows, then run

~~~powershell
dotnet build .\DxvkManager\DxvkManager.csproj -c Release
dotnet run --project .\DxvkManager\DxvkManager.csproj
dotnet run --project .\DxvkManager.Tests\DxvkManager.Tests.csproj -c Release
~~~

The optional network test takes the arguments -- --network after the test
command. Tests use temporary folders and do not modify installed games.

## Feedback

Open a GitHub issue with the game, detected API, Windows version and a short
description of what happened. Remove personal paths from logs before sharing.

Prism is an independent prototype. DXVK is maintained at
https://github.com/doitsujin/dxvk and is downloaded directly from its releases.
No DXVK binaries are bundled with Prism.

## Support Prism

If Prism is useful to you, you can support its development on
[Cash App](https://cash.app/$jdeane74). Thank you!
