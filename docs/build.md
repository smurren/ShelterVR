# Build and run ShelterVR 1.0.0

This guide takes you from the public source to a working VR installation. You'll compile both `ShelterVR.exe` and `ShelterVR Maintenance.exe` locally. You can skip the prebuilt ShelterVR download entirely.

The build uses third-party tools and libraries, including prebuilt OpenVR and Mono.Cecil binaries. You'll get them directly from their publishers below. To review the build before running it, start with [build.ps1](../build.ps1), the [pinned inputs](../input/pins.json) and the [toolchain script](../tools/g2a/Toolchain.ps1).

## 1. Get the source and prerequisites

1. On the [v1.0.0 release page](https://github.com/smurren/ShelterVR/releases/tag/v1.0.0), download **Source code (zip)**. The similarly named `ShelterVR-1.0.0-windows.zip` is the prebuilt player package.
2. Extract the source to a short, writable path outside the game folder, such as `C:\src\ShelterVR`. Avoid commas in the path because the compiler uses them to separate resource names. Find the folder containing `build.ps1` and `README.md`. That's the **source folder** for the rest of this guide.
3. Install the original Windows Steam version of Shelter (2013), build `2429448`. In Steam, right-click Shelter and choose **Manage → Browse local files**. Keep the path to the folder containing `Shelter.exe` handy.
4. Use 64-bit Windows PowerShell 5.1 with the .NET Framework 3.5 and 4.x C# compilers installed. The older compiler targets Shelter's Unity runtime. To play, you'll also need [the usual VR requirements](../README.md#requirements).

Open **Windows PowerShell** (64-bit, not PowerShell 7 or Windows PowerShell (x86)) in the source folder. These checks should print `5.1` followed by four `True` values.

```powershell
$PSVersionTable.PSVersion.ToString(2)
[Environment]::Is64BitProcess
Test-Path -LiteralPath .\build.ps1
Test-Path -LiteralPath "$env:WINDIR\Microsoft.NET\Framework\v3.5\csc.exe"
Test-Path -LiteralPath "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
```

If either compiler is missing, install the corresponding **.NET Framework** version for your version of Windows before continuing. The modern .NET SDK alone does not provide these paths. You do not need Visual Studio or Git.

## 2. Put the dependencies in place

Create `local\deps` inside the source folder. The build does not download dependencies.

- **[LLVM-MinGW 20261202](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261202)** — Download `llvm-mingw-20261202-ucrt-x86_64.zip` into `local\deps`. Leave this ZIP intact. The build checks its SHA-256 and verifies the extracted tools against the archive.
- **[OpenVR 2.5.1](https://github.com/ValveSoftware/openvr/tree/v2.5.1)** — Download the source ZIP for tag `v2.5.1` and extract it. From the extracted folder, copy `LICENSE`, both headers listed below from `headers`, and the DLL and signature from `bin\win32`. Put all five files directly in `local\deps\openvr-2.5.1`. Use the **win32** files even on 64-bit Windows.
- **[Mono.Cecil 0.11.6](https://www.nuget.org/packages/Mono.Cecil/0.11.6)** — Choose **Download package** to get `mono.cecil.0.11.6.nupkg`. Open it as a ZIP archive (rename a copy to end in `.zip` if needed) and extract `lib\net40\Mono.Cecil.dll` into `local\deps\mono.cecil-0.11.6`.

Check these paths relative to the source folder. Leave out the parent folders from the downloaded packages.

```text
local/deps/llvm-mingw-20261202-ucrt-x86_64.zip
local/deps/openvr-2.5.1/LICENSE
local/deps/openvr-2.5.1/openvr.h
local/deps/openvr-2.5.1/openvr_capi.h
local/deps/openvr-2.5.1/openvr_api.dll
local/deps/openvr-2.5.1/openvr_api.dll.sig
local/deps/mono.cecil-0.11.6/Mono.Cecil.dll
```

## 3. Compile and package

Close Shelter. In the same PowerShell window, run these two lines, then paste the Steam game folder path when prompted. Enter the folder path without quotation marks.

```powershell
$game = Read-Host 'Folder containing the original Shelter.exe'
.\build.ps1 -GameDirectory $game
```

The script checks 57 original game files, verifies the dependencies, extracts LLVM-MinGW on first use and compiles the mod and both applications. Each build creates a new folder. Use the ZIP path printed by this run.

```text
local\release-<unique ID>\ShelterVR-1.0.0-windows.zip
```

The same folder contains the ZIP's `.sha256` and `.build.json` files. You only need the ZIP to play. Leave the intermediate files in the build folder.

If Windows marks the downloaded scripts as blocked, review the source first. If you trust it, right-click the downloaded source ZIP, select **Properties → Unblock** if available, then extract it again to a fresh folder and repeat the setup. If your computer restricts running local scripts, follow your administrator's policy.

If a file check fails, confirm the Steam build, dependency versions and file locations above. If PowerShell cannot find `build.ps1`, check that you're in the folder containing that file.

## 4. Play your build

1. Find the ZIP at the path printed by the build. Extract **that entire ZIP** to a fresh writable folder outside the source tree, Steam and Program Files, such as `C:\Games\ShelterVR-Local`.
2. Start SteamVR and wait for your headset to be ready.
3. In the folder you just extracted, double-click **ShelterVR.exe**. The first launch verifies your Steam copy, prepares a separate game folder and opens the title in VR.
4. For later sessions, start SteamVR and run the same executable. **ShelterVR Maintenance.exe** is optional and handles repairs and removal.

A new installation folder has its own VR profile. If you already play ShelterVR, see [Saves and settings](../README.md#saves-and-settings) before moving any progress. See [Controls](../README.md#controls) to get started.

## Checking your build

The published SHA-256 checksum identifies the exact Windows ZIP distributed with the release. Your own ZIP may have a different hash because legacy compilers can generate different timestamps and module IDs.

The v1.0.0 Windows package was built and tested before the public repository was created. The tag contains the corresponding source and build instructions. The accompanying `.build.json` identifies the packaged files and dependencies by version or hash. It does not identify a Git revision.

## Source layout

The numbered directories and assembly names are historical identifiers. The build selects the player configuration and compiles the managed files listed in `input/pins.json` together. Some contain diagnostic helpers used during development. No separate test tools or recorded data are required.

- `src/g1b` and `src/g1c` contain Unity startup and display integration.
- `src/g2b` and `src/g3` contain session checks, the OpenVR bridge, rendering, interface and controls. SteamVR action and binding files are in `tools/g3`.
- `src/g6` contains the portable launcher and maintenance application.
- `input/stock.txt` and `input/prepared.txt` list file hashes. The launcher embeds the preparation script, which includes the windowed startup patch. References in its comments to earlier tools describe the origin of that code. The script runs on the private game copy and the launcher checks the resulting hashes. If you change a game transformation, update the prepared manifest to match. The maintenance companion runs the adjacent launcher with `--manage`.
