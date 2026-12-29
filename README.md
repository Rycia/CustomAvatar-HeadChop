# CustomAvatar HeadChop

[![Download](https://img.shields.io/github/v/release/Rycia/CustomAvatar-HeadChop?label=Download&color=167c68)](https://github.com/Rycia/CustomAvatar-HeadChop/releases/latest)
![Beat Saber](https://img.shields.io/badge/Beat_Saber-PC_1.43.0-2266bb)
![Custom Avatars](https://img.shields.io/badge/Custom_Avatars-5.4.13-7046ab)
[![License](https://img.shields.io/badge/license-MIT-444)](LICENSE)

**Look down and see your body without looking through your avatar’s face.** HeadChop automatically hides the neck, head, eyes and head-mounted accessories in first person. Mirrors and external cameras keep the full avatar.

[Download the latest ZIP](https://github.com/Rycia/CustomAvatar-HeadChop/releases/latest) · [Installation](#installation) · [Report a problem](https://github.com/Rycia/CustomAvatar-HeadChop/issues/new)

## Why HeadChop?

Custom Avatars’ built-in first-person exclusions work on whole objects. If the face and body share one skinned mesh, excluding that object hides the entire body. There is no built-in option to scale just the Humanoid neck bones for the viewer.

HeadChop locates the local avatar’s Humanoid rig at runtime and builds a first-person view of the same mesh. **No Unity edits, extra avatar components, re-export, calibration or new options menu.** Switch avatars as usual.

## Installation

1. Choose your **Beat Saber 1.43.0** PC instance. Install BSIPA and [Custom Avatars 5.4.13](https://github.com/nicoco007/BeatSaberCustomAvatars/releases) with its normal dependencies. Close the game before installing HeadChop.
2. Download the ZIP beginning with `CustomAvatarHeadChop-` from [Releases](https://github.com/Rycia/CustomAvatar-HeadChop/releases/latest). The source archives do not contain the compiled plugin.
3. In BSManager, drag the ZIP onto the **Mods** tab for that instance. For manual installation, extract it into the folder containing `Beat Saber.exe`. Check for `Plugins/CustomAvatarHeadChop.dll`.
4. Enable first-person body visibility in Custom Avatars and select a Humanoid avatar. If you use Camera2, keep avatar visibility enabled on the cameras where you want the avatar to appear.

Custom Avatars is the only required mod beyond the BSIPA loader. Camera2 and extended tracker support are optional. Avoid running a second head-hiding mod on the same avatar.

To uninstall, close the game and remove `Plugins/CustomAvatarHeadChop.dll`. Your avatar files and settings stay intact.

## Which cameras see the head?

| View | HeadChop behavior |
| --- | --- |
| Active stereo headset view | Hide the head and neck |
| Camera2 FirstPerson | Hide the head and neck |
| Camera2 Positionable or Attached | Keep the original avatar |
| Mirrors, spectator cameras and unknown views | Keep the original avatar |

HeadChop respects the first-person visibility toggle. It does not force an avatar into a view that has disabled avatar rendering.

## Changes in 2026.12.28.5

HeadChop preserves the original motion of body vertices whose combined hidden bone weight is 25% or less. This helps prevent thin stretches around collars and shoulders on mixed skins. The rule uses bone weights and works without avatar names or extra components.

## Changes in 2026.12.28.4

HeadChop brings the near clipping plane to 5 mm during headset and Camera2 FirstPerson renders so nearby body surfaces stay visible when you look down. Cameras already set closer keep their setting. HeadChop restores the previous distance after rendering and leaves mirrors and external views alone.

## Changes in 2026.12.28.3

HeadChop now reuses Unity’s world-space bounds for skins with Update When Offscreen enabled. The first-person renderer refreshes those bounds before each first-person camera. Skins with manual bounds keep their local bounds, including when switching modes at runtime. No settings or avatar changes are required.

## Changes in 2026.12.28.2

- Avatar changes are picked up before the next normal camera pass. A periodic check remains for manager and camera discovery. Replacing a skinned mesh also triggers a rebuild.
- New Camera2 views can be recognized on their first render. Only the registered output camera inherits its controller’s mode.
- The first-person skin follows material swaps, renderer and material property blocks, blendshapes, bounds, sorting and probe settings. Multiple first-person views share the same update each frame.
- HeadChop recognizes accessories outside the head hierarchy when an active Parent or Position Constraint fully drives all three position axes from head-linked sources. Mixed body targets, partial constraints and rotation-only links do not qualify. The plugin checks these links when building the view.

## How it works

- The plugin uses the Humanoid **Neck** mapping, falling back to **Head** when the neck is absent or also parents an upper arm. It includes mapped eyes and jaw bones.
- Mixed skins use a first-person renderer. Head bones point to a zero-scale proxy at the neck. When body vertices need protection, a temporary mesh copy gives those vertices separate references to the live bones. The copy uses additional memory while the avatar is loaded and is discarded on a rebuild or avatar switch.
- Head-only renderers and objects parented under the head, such as hair or glasses, are hidden for the first-person pass. The original renderer is restored for external views and nested mirror renders.
- The animated bones keep their transforms. Chest constraints, IK and physics continue to use the original hierarchy. The plugin never writes to the avatar bundle.

A valid Unity Humanoid mapping is required. Hair controlled entirely by unrelated bones, loose accessories outside the hierarchy, unusual shader effects and custom camera systems may need separate handling. The extra skinned renderers can increase rendering cost on complex avatars.

## Compatibility and troubleshooting

This release targets PC Beat Saber 1.43.0 with Custom Avatars 5.4.13. In desktop tests of 2026.12.28.2, BSIPA loaded the mod in-game. Camera2 0.6.119 logged first-person hiding on its FirstPerson camera and normal rendering on its Positionable camera. Seven Unity prefab and bundle tests passed. For 2026.12.28.3, silhouette pixel counts matched the previous release across 18 moving and rotated views. In 2026.12.28.4, a Unity camera test rendered a surface 6 mm away during the first-person pass and restored the original 10 cm setting afterward. The new clipping distance still needs in-headset verification.

Search the instance’s `Logs/_latest.log` for `[HeadChop]`. A **Humanoid root** line confirms the detected bone. Camera entries report `first=True` when hiding is active and `first=False` when the normal avatar is used.

If something looks wrong, [open an issue](https://github.com/Rycia/CustomAvatar-HeadChop/issues/new) with the game and mod versions, camera mode, affected part of the avatar and relevant log lines. Remove personal paths and private details before posting.

## Development

Use PowerShell 7 and a .NET SDK. Point the build script at a modded instance that has Custom Avatars installed.

```powershell
./build.ps1 -GamePath 'D:\Games\Beat Saber'
```

The script reads the local game references and writes a DLL and a BSManager-compatible ZIP to `dist/`. Add `-BeatMods` to produce a submission ZIP with matching assembly metadata under `dist/BeatMods/`. Neither build modifies the game. To run the skinning checks in an isolated Unity editor project, include `src/HeadView.cs` and put `tests/HeadChopTests.cs` under `Assets/Editor`. Call `HeadChopTests.Verify` on a disposable instance of a Humanoid avatar.

GitHub tags and ZIP filenames use `YYYY.MM.DD.build`. The BSIPA manifest combines month and two-digit day into one numeric component. For example, `2026.12.28.1` maps to `2026.1228.1`, and `2027.01.05.1` maps to `2027.105.1`. Increment the build for each release that day and restart at 1 on a new day.

## Test coverage

The Unity checks exercise head-only and mixed skins, a weighted neck seam, unchanged body vertices on readable meshes, missing-neck fallback, constraint targets, appearance changes, mesh replacement, repeated disposal, nested cameras, interrupted renders and visibility masks.

In a Unity 2021.3.16f1 editor benchmark, Sombre’s median CPU time per simulated first-person pass fell from 63.4 to 16.3 microseconds compared with 2026.12.28.2. The other two bundles measured 7.5 versus 7.1 and 51.6 versus 49.2 microseconds. Each median covers 12 batches of 300 passes. These measurements exclude camera discovery, the game, avatar loading and GPU work. Actual frame cost depends on the rig, shaders and camera setup.

## Credits

An independent community plugin by [Rycia](https://github.com/Rycia). Thanks to the maintainers of Custom Avatars, Camera2, BSIPA and BSManager. [MIT licensed](LICENSE). No third-party libraries, game files or avatar assets are distributed here.
