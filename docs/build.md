# ShelterVR v1.0.1 development build guide

**Building the current release?** Get **Source code (zip)** from the [v1.0.0 release](https://github.com/smurren/ShelterVR/releases/tag/v1.0.0) and follow the [matching build guide](https://github.com/smurren/ShelterVR/blob/v1.0.0/docs/build.md).

**Development status** — The original 1.0.1 candidate was withdrawn after a Microsoft Defender detection. These instructions describe the source workflow for future qualification. There is no approved 1.0.1 download. Keep normal security protections enabled and stop if Windows flags a file.

The `main` branch contains development work for v1.0.1. The steps below document how the launcher and maintenance app are built for review. Do not run an unqualified build.

The build uses third-party tools and libraries, including prebuilt OpenVR and Mono.Cecil binaries. You'll get them directly from their publishers below. To review the standalone build, start with [build.ps1](https://github.com/smurren/ShelterVR/blob/main/build.ps1), the [pinned inputs](https://github.com/smurren/ShelterVR/blob/main/input/pins.json) and the [toolchain script](https://github.com/smurren/ShelterVR/blob/main/tools/g2a/Toolchain.ps1).

## 1. Get the source and prerequisites

1. To inspect the development source, open [ShelterVR on GitHub](https://github.com/smurren/ShelterVR/tree/main) and choose **Code → Download ZIP**. This gives you a snapshot of `main`. For release qualification, use a clean checkout of the reviewed commit as described under [Distribution qualification](#distribution-qualification).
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
local\release-<unique ID>\ShelterVR-1.0.1-windows.zip
```

The same folder contains the ZIP's `.sha256` and `.build.json` files. Keep these and the intermediate files for verification. A successful build alone does not qualify the ZIP for play or distribution.

If Windows blocks a script, stop and follow your administrator's policy.

If a file check fails, confirm the Steam build, dependency versions and file locations above. If PowerShell cannot find `build.ps1`, check that you're in the folder containing that file.

## 4. Installation after qualification

These steps apply only after release qualification is complete. For play today, use [v1.0.0](https://github.com/smurren/ShelterVR/blob/v1.0.0/README.md).

1. Find the ZIP at the path printed by the build. Extract **that entire ZIP** to a fresh writable folder outside the source tree, Steam and Program Files, such as `C:\Games\ShelterVR-Local`.
2. Start SteamVR and wait for your headset to be ready.
3. In the folder you just extracted, double-click **ShelterVR.exe**. The first launch verifies your Steam copy, prepares a separate game folder and opens the title in VR.
4. For later sessions, start SteamVR and run the same executable. **ShelterVR Maintenance.exe** is optional and handles repairs and removal.

A new installation folder has its own VR profile. If you already play ShelterVR, see [Saves and settings](../README.md#saves-and-settings) before moving any progress. See [Controls](../README.md#controls) to get started.

## Checking your build

### Reviewed inputs

Both build paths read [Approved.json](../tools/g6/Approved.json) through [Inventory.ps1](../tools/g6/Inventory.ps1). The verifier pins the SHA-256 of the UTF-8 policy text with LF line endings. No verification step writes or learns an approval. Keep the reference stock and prepared files byte-exact. The public source build can still use an extracted source ZIP. Missing or changed approved inputs stop the build.

Both builds compile `src/g6/Readiness.cs` and `Observer.cs` directly into the launcher. The policy pins both sources and the independent development reference `tools/g2b/Readiness.ps1`. The source snapshot includes all three. Removing the script from the payload leaves exactly 18 resources. The launcher still hosts Windows PowerShell through System.Management.Automation for preparation and uses Mono.Cecil. Maintenance does not check SteamVR.

| Launcher resources | Approved relationship |
|---|---|
| `stock`, `prepared` | 57 verified originals and an exact 71-path deployment. Preserve 54 original hashes. Check the Unity dispatch, managed game hooks and resident audio against three reviewed output hashes. |
| `prepare` | Exact approved private-copy transformations. The exported preparation script must match the assembled version. |
| `cecil` | Pinned Mono.Cecil 0.11.6 net40 assembly for local managed transformations. |
| Two ShelterVR DLLs | Newly compiled managed integration and native VR plug-in. Hash every byte at compiler output and verify the same digest through staging, manifest and resource records. |
| OpenVR DLL and signature | Approved Valve win32 loader and detached signature from the verified SDK. |
| Action manifest and nine layouts | Exact JSON hashes, controller types and binding filenames, including the Sony type and its historical filename. |

The two mod DLL rows in the reviewed input template are placeholders. The generated manifest must use this build's full DLL hashes. Never strip timestamps, GUIDs or other executable bytes for acceptance. Separate builds may have different digests. Investigate differences against the reviewed source, compiler identities and compiled code before distribution.

### Reviewing a future revision

1. Review the intended change against the original game and publisher records. Compare the exact affected paths, controller relationships and expected outputs. Retain the previous baseline. Independently verify any new transformation results and dependency signatures.
2. Change only the relevant expectations in the policy, template and source pins in a reviewed source change. For a managed file list change, review the ordered compiler list and its pipe-joined UTF-8 digest in `Assert-ManagedList`. Update the policy digest in `Get-ApprovedInventory` after reviewing the diff. Coordinate related fixture expectations, export lists and build contracts. Never promote candidate data automatically.
3. Run `& .\tests\inventory.ps1` and `& .\tests\release.ps1` with Windows PowerShell. The inventory tests use inert files. Changing a layout or removing a launcher resource requires explicit changes to its contract. Also run `& .\tests\readiness\Test.ps1` and `& .\tests\lifecycle\Test.ps1` in separate fresh shells. Both use synthetic process records.

### Distribution qualification

For a future authorized release, retain the reviewed full public commit and approved policy digest separately. Use a clean checkout at that revision. Development snapshots with local changes and unversioned source ZIPs cannot qualify. Use ordinary user privileges on an independently verified Windows environment with normal protections. Complete the standard NuGet package signature, timestamp, chain and revocation checks before using Cecil for qualification. Resolve any errors without trust exceptions.

Before building, compare a fresh checkout with the reviewed export by relative path and SHA-256. Keep the source tree's `.gitattributes` rule for byte-exact files. Check both readiness sources, the launcher fixture pins, preparation script, manifests and controller JSON. Stop on conversion warnings affecting pinned bytes. Review the affected paths and checkout rules before retrying. Never refresh a digest simply to accept a line-ending change.

In a fresh x64 Windows PowerShell session, run the following with the matching build folder and the two independently reviewed values. Keep this output local.

```powershell
& .\tools\g6\Test-Qualification.ps1 -Package $buildFolder -Revision $reviewedCommit -InventoryDigest $reviewedDigest
```

The gate rechecks provenance, source and tool identities, both generated DLLs, deployment inventory, public sidecars and ZIP, then uses the pinned Cecil library to inspect the launcher resources as data. A pass covers build integrity only. Independent reproduction, security review, installation and gameplay acceptance remain separate. Release records are unsigned. The trust anchor is the separately reviewed revision and inventory, including the verifier itself.

The packager reopens the completed ZIP and requires exactly the seven approved payload names plus `SHA256SUMS.txt`. It checks each member against the expected SHA-256, reconstructs the internal list, and checks the detached checksum before writing and checking the public build record. A failed command invalidates the output even if a ZIP remains on disk. Compare downloaded files with a separately trusted release digest. Matching checksums alone cannot authenticate a publisher or establish that software is safe.

Only the ZIP, its `.sha256` and its `.build.json` are distribution files. Keep `provenance.local.json`, intermediate outputs and logs private. The local record captures the source revision and worktree changes when building in Git, source and build-script hashes, compiler identities, dependency pins, compiler resource inputs and the hash of the local build record. A source ZIP is marked unversioned. Keep its original source digest and release revision separately. Record the public tag and reviewed public commit in release notes.

For an offline tooling check, run `& .\tests\release.ps1` in Windows PowerShell from the source root. It uses text fixtures only. To recheck an archive against an independently retained, approved build record, dot-source `. .\tools\g6\Release.ps1` and call `Assert-ReleaseArchive $zipPath (Get-Content -Raw -LiteralPath $approvedRecordPath | ConvertFrom-Json)` with absolute paths. Keep the detached checksum beside the ZIP.

When a release is published, its SHA-256 checksum identifies the exact Windows ZIP distributed with it. Your own ZIP may have a different hash because legacy compilers can generate different timestamps and module IDs.

The accompanying `.build.json` identifies the packaged files and dependencies by version or hash. The build reads the nine default bindings in `tools/g3/pad-actions.json`, checks their controller types and embeds the manifest and all nine profiles in the launcher. The generated `prepared.txt` lists 71 files. The first launch or update prepares those files in the separate game copy.

## Source layout

The numbered directories and assembly names are historical identifiers. The build selects the player configuration and compiles the managed files listed in `input/pins.json` together. Some contain diagnostic helpers used during development. No separate test tools or recorded data are required.

- `src/g1b` and `src/g1c` contain Unity startup and display integration.
- `src/g2b` and `src/g3` contain session checks, the OpenVR bridge, rendering, interface and controls. SteamVR action and binding files are in `tools/g3`.
- `src/g6` contains the portable launcher and maintenance application.
- `input/stock.txt` and `input/prepared.txt` list file hashes. The launcher embeds the preparation script, which includes the windowed startup patch. References in its comments to earlier tools describe the origin of that code. The script runs on the private game copy and the launcher checks the resulting hashes. If you change a game transformation, update the prepared manifest to match. The maintenance companion runs the adjacent launcher with `--manage`.

## Optional controller checks

With Python 3 and a C++17 compiler available, run `python tests/check-controllers.py` and `python tests/check-gesture.py` from the source folder. Set `CXX` to the compiler executable if you use a compiler other than `g++`. The first check reads each layout and exercises the native input adapter with simulated OpenVR data. The second translates the managed routing and hold logic into a standalone timing test. Both work without starting SteamVR or Shelter.
