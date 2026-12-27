# ShelterVR v1.0.1

**Draft — unreleased**

Release checks are still in progress. The update and installation steps below are for the future release. For now, use [ShelterVR v1.0.0](https://github.com/smurren/ShelterVR/releases/tag/v1.0.0).

Play [Shelter](https://store.steampowered.com/app/244710/Shelter/) in third-person VR with SteamVR. ShelterVR supports all five campaign chapters and Nurture.

**Requires the Windows Steam version of Shelter (2013), build `2429448`.** The game is sold separately.

Press **F4** during play to toggle the original camera tint, aligned separately for each eye. It starts off and resets when you quit.

## Controller update

- Added default SteamVR layouts for Valve Index, Steam Frame, HTC Vive wands, Vive Cosmos, Vive Focus 3, Windows Mixed Reality and Pico.
- Added pause and recenter to the Quest / Oculus Touch layout and every new layout. Hold the listed recenter button for about 0.65 seconds. PS VR2 Sense keeps its Options tap and both-stick recenter shortcut.
- Updated the Sense layout to match the native PlayStation VR2 driver. If you use a custom layout, try the new default first.
- An unbound optional action no longer disables the whole controller pair.

**Testing coverage.** Of the nine VR controller families, only PS VR2 Sense has prior hardware coverage (v1.0.0). The updated Sense layout awaits a headset check. The other eight defaults have not been tested on their respective controllers. See the [button table](../README.md#vr-motion-controllers) for each layout.

**Updating from v1.0.0?** Close the game, back up `Profile`, then extract the new Windows ZIP over the existing mod folder. Start SteamVR and run **ShelterVR.exe**. If you use custom bindings, select the new default or add Pause and Recenter in SteamVR.

## Installation

1. Once v1.0.1 is released, download **ShelterVR-1.0.1-windows.zip** from its release assets.
2. Extract the entire ZIP into a writable folder outside Steam and Program Files.
3. Close Shelter. Start SteamVR and wait for your headset to be ready.
4. Double-click **ShelterVR.exe**. It prepares a separate game copy on first launch and takes you directly into VR.

ShelterVR leaves your Steam installation untouched. It imports an existing save if available, then keeps VR progress separate. To repair or remove the VR copy while keeping your saves and settings, use **ShelterVR Maintenance.exe**.

See the [player guide](../README.md) for controls, compatibility, troubleshooting and known limitations.

## Source code

Prefer to build it yourself? Once the release is available, choose **Source code (zip)** from its assets and follow the [build guide](../docs/build.md). You can compile both ShelterVR applications without downloading our executables.

ShelterVR is free and open source under the MIT License. A SHA-256 checksum and build record will accompany the Windows ZIP.
