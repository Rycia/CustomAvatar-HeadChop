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

## How it works

- The plugin uses the Humanoid **Neck** mapping, falling back to **Head** when the neck is absent or also parents an upper arm. It includes mapped eyes and jaw bones.
- For mixed body and head meshes, a temporary renderer shares the original mesh. Bone references in the hidden subtree point to a zero-scale proxy at the neck. Other references still follow the animated skeleton.
- Head-only renderers and objects parented under the head, such as hair or glasses, are hidden for the first-person pass. The original renderer is restored for external views and nested mirror renders.
- The animated bones keep their transforms. Chest constraints, IK and physics continue to use the original hierarchy. The plugin never writes to the avatar bundle.

A valid Unity Humanoid mapping is required. Hair controlled entirely by unrelated bones, loose accessories outside the hierarchy, unusual shader effects and custom camera systems may need separate handling. The extra skinned renderers can increase rendering cost on complex avatars.

## Compatibility and troubleshooting

The first release targets PC Beat Saber 1.43.0 with Custom Avatars 5.4.13. BSIPA loaded the mod in-game. Camera2 0.6.119 logged first-person hiding on its FirstPerson camera and normal rendering on its Positionable camera. Unity checks covered seven prefab or bundle loads, including rigs with active constraints. Live headset and mirror appearance still need visual confirmation.

Search the instance’s `Logs/_latest.log` for `[HeadChop]`. A **Humanoid root** line confirms the detected bone. Camera entries report `first=True` when hiding is active and `first=False` when the normal avatar is used.

If something looks wrong, [open an issue](https://github.com/Rycia/CustomAvatar-HeadChop/issues/new) with the game and mod versions, camera mode, affected part of the avatar and relevant log lines. Remove personal paths and private details before posting.

## Development

Use PowerShell 7 and a .NET SDK. Point the build script at a modded instance that has Custom Avatars installed.

```powershell
./build.ps1 -GamePath 'D:\Games\Beat Saber'
```

The script reads the local game references and writes a DLL and a BSManager-compatible ZIP to `dist/`. It does not modify the game. To run the skinning checks in an isolated Unity editor project, include `src/HeadView.cs` and put `tests/HeadChopTests.cs` under `Assets/Editor`. Call `HeadChopTests.Verify` on a disposable instance of a Humanoid avatar.

GitHub tags and ZIP filenames use `YYYY.MM.DD.build`. The BSIPA manifest combines month and two-digit day into one numeric component. For example, `2026.12.28.1` maps to `2026.1228.1`, and `2027.01.05.1` maps to `2027.105.1`. Increment the build for each release that day and restart at 1 on a new day.

## Credits

An independent community plugin by [Rycia](https://github.com/Rycia). Thanks to the maintainers of Custom Avatars, Camera2, BSIPA and BSManager. [MIT licensed](LICENSE). No third-party libraries, game files or avatar assets are distributed here.
