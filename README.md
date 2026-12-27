# ShelterVR

ShelterVR is a free, open-source third-person VR mod for [Shelter](https://store.steampowered.com/app/244710/Shelter/) (2013) by Might and Delight. It supports all five campaign chapters and Nurture.

**Current release — v1.0.0**

[Download ShelterVR](https://github.com/smurren/ShelterVR/releases/tag/v1.0.0) · [Installation and controls](https://github.com/smurren/ShelterVR/blob/v1.0.0/README.md)

I'm currently working on v1.0.1, which adds expanded VR controller support and an optional camera tint toggle. The controls described below reflect the upcoming update.

## Features

- Look around independently of the third-person camera with stereoscopic rendering and positional and rotational head tracking.
- See menus, loading transitions, prompts and end credits in the headset.
- Play with a gamepad, keyboard and mouse, or SteamVR motion controllers. The upcoming v1.0.1 update expands support to nine default layouts.
- Launch a separate VR copy while keeping the original Steam installation intact.

## Requirements

- The Windows Steam version of Shelter (2013), build `2429448`. Other versions and modified game files may fail verification.
- A 64-bit Windows PC with Windows PowerShell 5.1, desktop .NET Framework 4.x and a VR-capable GPU with OpenGL support.
- SteamVR and a compatible headset.
- At least 700 MiB of free space for game preparation, plus room for saves and logs.

## Installation

1. Follow **Download ShelterVR** above and choose `ShelterVR-1.0.0-windows.zip` from the v1.0.0 release assets.
2. Extract the entire ZIP into a writable folder outside Steam and Program Files, such as `C:\Games\ShelterVR`.
3. Close Shelter. Start SteamVR and wait for your headset to be ready.
4. Double-click **ShelterVR.exe** and face forward as the title appears.

The first launch can take a moment while ShelterVR verifies the game and prepares a separate `Game` folder. If prompted, right-click Shelter in Steam, choose **Manage → Browse local files** and select the folder containing the original `Shelter.exe`.

For future VR sessions, start SteamVR and double-click **ShelterVR.exe**. Launch Shelter through Steam to play on a monitor.

## Controls

Keep the game window focused. When switching controllers, release the controls on the first device before using the next one. Face forward and hold the listed recenter control for about 0.65 seconds. **F3** recenters the menu or game at any time. **F8** switches to desktop view until you restart.

### Mouse, Keyboard and Gamepad

Use Shelter’s original keyboard and mouse controls during play. In menus, use the arrow keys, Enter and Escape, or point and click in the game window.

| Action | Xbox | DualShock 4 / DualSense |
| --- | --- | --- |
| Move | Left stick | Left stick |
| Turn camera / adjust height | Right stick | Right stick |
| Navigate menus / adjust sliders | Left stick or D-pad | Left stick or D-pad |
| Confirm, interact, pick up or drop food | A | Cross |
| Back / dismiss credits | B | Circle |
| Sneak / run | LT / RT | L2 / R2 |
| Pause / resume | Menu | Options |
| Recenter | Hold both stick buttons | Hold L3 + R3 |

**Coming in v1.0.1** — Press **F4** during play to toggle Shelter's original camera tint. It starts off each time you launch the game. Your choice lasts until you quit. The tint follows each eye and can make some scenes look brighter.

### VR Motion Controllers

The layouts below are coming in **v1.0.1**. For the current download, see the [v1.0.0 controls](https://github.com/smurren/ShelterVR/blob/v1.0.0/README.md#controls).

Use both controllers together like a gamepad. Use the left stick to move, navigate menus and adjust sliders. Turn the camera and adjust its height with the right stick. **Vive wands** use the trackpads instead. Pull the left trigger to sneak or the right trigger to run.

Use Confirm to interact, pick up food or drop it. Back also dismisses the credits. Tap **Pause** to pause or resume. Face forward and **hold Recenter for about 0.65 seconds** in menus or during play. You can also hold both stick buttons together (L3 + R3) on any layout with clickable sticks.

| Controller | Confirm / Interact | Back | Pause / Resume | Recenter (hold) |
| --- | --- | --- | --- | --- |
| PS VR2 Sense | Right Cross | Right Circle | Tap right Options | L3 + R3 |
| Meta Quest / Oculus Touch | A | B | Y | X |
| Valve Index | Right A | Right B | Left B | Left A |
| Steam Frame | A | B | Right Menu | Left View |
| HTC Vive wands | Right grip | Left grip | Right menu | Left menu |
| HTC Vive Cosmos | A | B | Y | X |
| HTC Vive Focus 3 | A | B | Y | X |
| Windows Mixed Reality | Right grip | Left grip | Right menu | Left menu |
| Pico | A | B | Y | X |

**PS VR2 Sense** supports a short tap of right Options to pause or resume. Holding Options uses the headset’s own reset. The PS button stays available for the SteamVR dashboard.

**Testing coverage.** PS VR2 Sense is the only VR controller pair tested on hardware during development. The updated Sense profile still needs a headset check. The other eight layouts have been checked offline only. If something doesn’t work, please [report the controller model, button and result](https://github.com/smurren/ShelterVR/issues).

While ShelterVR is running, open SteamVR Settings, choose **Controllers > Manage Controller Bindings**, select the running game and edit a custom layout. When you update to v1.0.1, switch to the new default or add **Pause / resume** and **Recenter** to your existing layout. The Sense Options shortcut works separately.

## Saves and settings

On the first launch in a fresh folder, ShelterVR copies your existing Shelter save if it finds one. From then on, your VR progress and the original game’s progress stay separate.

Keep the **Profile** folder beside the launcher. It holds your VR settings and progress for both modes. Back it up with the game closed before moving or updating ShelterVR.

## Updating and removing

For a compatible update, close the game, back up **Profile** and extract the new ZIP into the same folder. ShelterVR checks and repairs the VR copy automatically each time you play. Keep extra files out of `Game`.

For optional maintenance, close the game and double-click **ShelterVR Maintenance.exe** in the extracted folder. Keep both applications together. The command `ShelterVR.exe --manage` also works.

- **Prepare or repair** lets you select a different Steam folder or rebuild damaged files without starting VR.
- **Remove VR copy** deletes the prepared game after confirmation and keeps **Profile**.

The window closes automatically on success. To remove ShelterVR entirely, move **Profile** and any personal files somewhere safe, then delete the remaining mod files. The original game needs no restoration.

## Compatibility and known limitations

- v1.0.0 was tested on PS VR2 through SteamVR at 120 Hz. Performance varies with your hardware, the scene and SteamVR resolution. Other headsets and refresh rates have limited test coverage.
- Controllers tested with v1.0.0 include Xbox Elite Series 2, DualShock 4 (USB), DualSense (USB) and PS VR2 Sense. SteamVR drivers can expose different button names or select an older personal binding. Check the selected layout if a control is missing.
- Fine detail in distant foliage can change with viewing angle. Some players may notice softer detail while turning their head.

## Troubleshooting

- **Game preparation fails.** Check the selected folder and Steam build. Back up other mods before using Steam's file verification. If ShelterVR reports unexpected files in the VR copy, move them somewhere safe and try **Prepare or repair** again.
- **VR won't start.** Close other VR games and check that SteamVR recognizes your headset.
- **Controls stop responding.** Focus the game window and release the sticks, triggers and buttons before trying again.
- **Sharing a log.** Review it for personal file paths before sharing.

## Building from source

To compile the current release yourself, follow the [v1.0.0 build guide](https://github.com/smurren/ShelterVR/blob/v1.0.0/docs/build.md). You'll still need the Steam game and SteamVR. The [development guide](docs/build.md) covers the upcoming v1.0.1 source, which is still under review.

## Credits and license

Shelter by Might and Delight. ShelterVR by smurren and contributors, released under the [MIT License](LICENSE). See [third-party notices](release/THIRD-PARTY-NOTICES.txt) for OpenVR, Mono.Cecil and compiler support. This is an unofficial mod. No original game files are distributed.
