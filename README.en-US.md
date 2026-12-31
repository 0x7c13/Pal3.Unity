<p align="center">
  <img width="128" align="center" src="Assets/Settings/AppIcons/game-icon-PAL3.png">
  +
  <img width="128" align="center" src="Assets/Settings/AppIcons/game-icon-PAL3A.png">
</p>
<h1 align="center">
  Pal3.Unity
</h1>
<p align="center">
  The Legend of Sword and Fairy 3 & The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian re-implementation using C#/Unity
</p>
<p align="center">
  <a href="README.md">简体中文</a> | English
</p>
<p align="center">
  <a style="text-decoration:none">
    <img src="https://img.shields.io/badge/unity-6-blue?style=flat-square" alt="Unity Version" />
  </a>
  <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/releases">
    <img src="https://img.shields.io/github/v/release/0x7c13/Pal3.Unity.svg?label=alpha&style=flat-square&color=yellow" alt="Releases" />
  </a>
  <a style="text-decoration:none">
    <img src="https://img.shields.io/badge/platform-Linux%20%7C%20Win%20%7C%20Mac%20%7C%20iOS%20%7C%20Android-orange?style=flat-square" alt="Platform" />
  </a>
  <a style="text-decoration:none">
    <img src="https://img.shields.io/badge/license-GPL--3.0-green?style=flat-square" alt="License" />
  </a>
  <a style="text-decoration:none">
    <img src="https://img.shields.io/github/repo-size/jasonstein/pal3.unity?style=flat-square" alt="Size" />
  </a>
</p>

# Intro
This is an open-source project that re-implements [The Legend of Sword and Fairy 3](https://en.wikipedia.org/wiki/Chinese_Paladin_3) and [The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian](https://en.wikipedia.org/wiki/Chinese_Paladin_3_Gaiden:_Wenqing_Pian) using C#/Unity. The implementation involves rewriting of the game logic, loading and utilizing the original game assets, and recreating the original game's behavior and effects. Please refer to the source code to see how it is been made.

Note: The Legend of Sword and Fairy 3 and The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian are original works of Softstar Technology (Shanghai) Co., Ltd., with copyrights belonging to Softstar Technology (Shanghai) Co., Ltd. and Softstar International Inc. (I might be wrong but please verify yourself). This project does not contain any game data from the original game. The project is under the GPL-3.0 license but is limited to the code of this project excluding Unity assets and other assets and plugins that I used and get from Unity Asset Store. Any textures, audio, video, or game data related to The Legend of Sword and Fairy 3 or The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian are not covered by this license.

## Release Status

Click a version badge to download the ZIP for your platform. [Release history](https://github.com/0x7c13/Pal3.Unity/releases) · [SHA-256 checksums](https://0x7c13.github.io/Pal3.Unity/SHA256SUMS.html)

| Game | Windows x64 | Windows ARM64 | Linux x64 | macOS | Android |
| --- | :---: | :---: | :---: | :---: | :---: |
| Sword and Fairy 3 | [![PAL3 Windows x64](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Windows_x64.html) | [![PAL3 Windows ARM64](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Windows_arm64.html) | [![PAL3 Linux x64](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Linux_x86_x64.html) | [![PAL3 macOS](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_macOS_universal.html) | [![PAL3 Android](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Android.html) |
| Sword and Fairy 3 Gaiden: Wenqing Pian | [![PAL3A Windows x64](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Windows_x64.html) | [![PAL3A Windows ARM64](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Windows_arm64.html) | [![PAL3A Linux x64](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Linux_x86_x64.html) | [![PAL3A macOS](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_macOS_universal.html) | [![PAL3A Android](https://0x7c13.github.io/Pal3.Unity/download-en.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Android.html) |

## How to run the project
Open the project with the Unity version specified in [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt). The project uses Unity 6.7 / URP 17.7 Forward+, with iOS 16 as the minimum iOS version.

  - Since the project itself does not contain any game data from the original game, you will need a copy of the original game files for The Legend of Sword and Fairy 3 or The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian (Link to the game on Steam: [The Legend of Sword and Fairy 3](https://store.steampowered.com/app/1536070) and [The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian](https://store.steampowered.com/app/1536080)).

  - Open `Scenes/Game` and press Play to run the game. Use `PAL3 / PAL3A → Resource Browser` to browse resources in Edit Mode.
  - The first time you open it, a folder selection window will automatically pop up. Please select the installation folder for The Legend of Sword and Fairy 3 (or The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian) on your computer.

### Custom cutscenes

Both games prefer the original BIK for story playback and the movie gallery, including movies in `movie.cpk` and `movie_end.cpk`. If a BIK is missing, place a video with the same base name in the game data folder under `movie/` or any of its subfolders. For example, if `Pal3op.bik` is missing, the game tries `Pal3op.webm` first, then `Pal3op.mp4`. File names are matched case-insensitively. WebM (VP8) and MP4 (H.264) are recommended. Playback depends on the device and decoder. Battle videos still use BIK.

## Display settings

The default frame-rate preference follows the display. The menu offers 30/60 fps and additional rates supported by the current device. Mobile high-refresh options must match the platform's presentation intervals: an Android device exposing only 60/120 Hz modes does not offer 90 fps. The base 30/60 options are caps and can adapt downward: on a device exposing only 90 Hz, the 60-fps cap adapts to 45 fps. Display changes and foreground recovery re-evaluate the runtime target without overwriting the saved preference. Unavailable saved targets show their adapted target. These are rendering targets, not guaranteed measured frame rates; system power and thermal limits still apply.

Desktop builds follow the current system refresh rate of the window's display without changing its resolution or display mode. Desktop v-sync now defaults to enabled, including existing installs without a saved `VSyncCount` key; an explicitly saved disabled preference is preserved. Incompatible v-sync and frame-rate caps use software pacing, indicated in the menu. Mobile synchronization is managed by the platform. Render resolution remains a manual scale with native-resolution UI; there is no automatic resolution adjustment.

## Editor tools

Open these tools from the `PAL3 / PAL3A` menu without entering Play Mode. Select the matching game's original data directory containing `basedata/` on first use.

- **Battle Editor**: Configure and test battles with random examples, presets, pause/step controls and replay. Tests do not update story progress.
- **Mini Game Editor** lets you select a game, set a random seed, pause, step and restart. Rewards and character changes stay in the sandbox.
- **Resource Browser**: Index, search and preview textures, models, scenes, scripts and other resources. Export original files or parsed data while keeping the game data read-only.

## How to run the game
  - In runtime, when the game is launched for the first time, it will search the [Application.persistentDataPath](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html) directory or the [StreamingAssets](https://docs.unity3d.com/6000.0/Documentation/Manual/StreamingAssets.html) directory to detect whether the game data exists. If the original game data files cannot be detected on desktop clients, the game will pop up a folder selection window for you to select the root directory of the original game installation files on the current device.
  - If the previous step is unsuccessful, please copy the entire "The Legend of Sword and Fairy 3" (or "The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian") original game installation directory to [Application.persistentDataPath](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html). Note: If you manually copy the game data to this directory, the folder name must be PAL3 for "The Legend of Sword and Fairy 3," and PAL3A for The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian. For iOS devices, please use iTunes to share the folder with the game application (this location is where the persistentDataPath is located), or you can package the original game data into the StreamingAssets folder during compilation with Unity, so you don't have to pick a folder when deployed.

## How to switch between two variants of the game
The version switching is implemented through [Custom scripting symbols](https://docs.unity3d.com/6000.0/Documentation/Manual/CustomScriptingSymbols.html). PAL3 corresponds to The Legend of Sword and Fairy 3, and PAL3A corresponds to The Legend of Sword and Fairy 3 Gaiden: Wenqing Pian. I added a shortcut button in the Unity editor menu bar for one-click switching (Menu bar->Pal3->Switch Variant->PAL3A). After switching, the corresponding game folder will automatically change from PAL3 to PAL3A.

## Screenshots with realtime lighting and toon shading enabled
![PAL3 卡通渲染+光影](Screenshots/PAL3_ToonShading_Lighting.png?raw=true)
![PAL3A 卡通渲染+光影](Screenshots/PAL3A_ToonShading_Lighting.png?raw=true)
![PAL3 卡通渲染+光追](Screenshots/PAL3_ToonShading_RayTracing.png?raw=true)

## About VFX and Toon Rendering
Both games default to **Enhanced**. Open **Game Settings → Graphics → Visual Effects** and set **Graphics Mode** to **Original** or **Enhanced**. Restart to apply the change. Original uses baked lighting and hides the enhanced options while retaining your preferences. Both modes use the shaders in this repository and local game data.

Enhanced includes toon shading, real-time lighting, character lighting and stronger firelight at night. Ambient occlusion, advanced water and fire shadows are on by default and can be turned off individually. The global plugin switch and new built-in plugins also default to on. Updates preserve saved preferences. Fire shadows also work in dark dungeons. The default limit is four shadowed lights on desktop and one on mobile. Set `Settings.ToonFireShadowBudget` to 0–4 in the debug console to adjust this limit.

Both games include **Wildlife** (飞羽游鳞). In Enhanced mode, birds fly over rooftops, butterflies settle on flowers, and fish swim through ponds and streams in selected outdoor scenes. You can toggle Wildlife in the plugin manager.

The screenshots above show the previous toon renderer. Supported story and scene effects in both games use the original data: effect groups, tasks, particles, textures, and models loaded from local CPK archives, rendered with this project's URP shaders and Unity components. Open `PAL3 / PAL3A → Effect Editor` in Unity to select a game, play effects, inspect objects, and edit group tasks and legacy particle curves. Save overrides to `Assets/Resources/Effects/PAL3Overrides.asset` or `PAL3AOverrides.asset` for use in the game. The resource browser links effect resources to Effect Editor. Group ID `-1` supports transport points in both games.

The current inventory covers all 56 PAL3 and 93 PAL3A story and scene root groups using original data. Transport points reproduce the original disc, two light cones, and colors selected by scene parameters. SPar keyframes, paths, six controller slots, and material blending are implemented independently; raw SPar fields are read-only in the editor. Battle-specific types receive context from the independent battle session; missing resources and unsupported inputs produce diagnostics.

All implementation code, shaders, and build resources are included in this repository. The game reads the player's local original game data at runtime; that data is not distributed with this project.

## Controls
  - Mouse and keyboard: Left mouse button to click and control character movement (arrow keys can also be used), A/D to control camera rotation, Spacebar to interact with nearby items or NPCs (also used as the jump button when available), tap M to open or close the panoramic map, hold M to toggle the minimap, N to open the world map, U or Esc to open the main menu, Tab key to switch characters (in the maze).
  - Gamepad: Left joystick to control character movement, move the right stick or hold LB / RB (PS L1 / R1, Switch L / R) to rotate the camera left or right, use gamepad south button to interact, tap Select (Xbox View / PS Share or Create / Switch −) to open or close the panoramic map, hold Select to toggle the minimap, press the right stick (R3) for the world map, Start for the main menu, LT / RT (PS L2 / R2, Switch ZL / ZR) to switch to the previous or next party leader in mazes.
  - Use the bottom face button (Xbox A / Switch B) to confirm and the right face button (Xbox B / Switch A) to go back. Confirm an item or equipment row to use or equip it. In battle, release the stick or D-pad and confirm the highlighted command. The left face button selects Attack and the top face button repeats the previous action. In PAL3, press it or R while the gauges fill to have the next manually controlled ally repeat their own last action once. Press Start to stop automatic combat for the party, even when only some members are acting automatically. Use the shoulder buttons (L1/R1 or LB/RB) to cycle through available commands. In PAL3, when Jingtian’s Magic Sword skill is ready, press the left trigger (L2 / LT / ZL) to highlight it, then confirm to use it. In PAL3A, once Nangong Huang unlocks the Spirit Wheel, press the left trigger to open it with Transform selected. Use the shoulder buttons to cycle through Transform and the five elements. Confirm to use the selection or go back to Attack.
  - Touchscreen: Only enabled on handheld devices with a touch screen, virtual joystick for movement, interaction button for interaction.

## Project State and Roadmap
Both games include the main story, most maze puzzles and most story effects.
Story battles, party progression, inventory, equipment and save/load are integrated.
PAL3 includes sword upgrades, the pawnshop, appraisal, fly swatting, camping, skiing
and sailing. PAL3A includes crafting, smelting and ghost hunting. End-to-end playthroughs,
branching endings and release builds on each platform are still being verified.

### Development and regression tests

- Use `Script.Trace true` in the in-game debug console to log the script ID, instruction offset and JSON arguments. Use `Script.Trace false` to turn it off. Tracing defaults to off. Warnings and exceptions remain enabled.
- From the repository root, run `dotnet test Tests/Core.Tests` for script protocols, model colors and BMP textures, or `dotnet test Tests/MiniGames.Tests` for minigame rules. Both default to PAL3. Append `-p:GameVariant=PAL3A` to test PAL3A. Neither requires Unity or game assets. See the [CI guide](.github/CI.md).
- Menus and minigames open known resource paths directly. Battles still index the archive to discover scenes.

## How to Contribute?
After changing owned C# sources, use the .NET SDK pinned in `global.json` and run
these commands from the project root:

```sh
dotnet run --project Tools/CodeStyle --
dotnet run --project Tools/CodeStyle -- --check
```

The formatter is a .NET tool and needs no Python, Unity installation or game data.
It uses Roslyn, `.editorconfig` and pinned StyleCop layout rules for whitespace,
separate statements and blank lines between members. It checks both PAL3 and
PAL3A conditional branches. By default, it formats changed lines and deletion
boundaries, preserving existing formatting elsewhere; explicit paths or `--all`
check whole files. The `Code style` workflow runs `dotnet test Tools/CodeStyle.Tests`
and the same formatting check for pull requests. See the
[tool README](.github/CodeStyle.md) for commands and scope. Run the relevant
Unity tests after formatting; ShaderLab/HLSL still needs manual formatting and
rendering validation.

Since the project is still in the early stages, many systems have not yet been implemented, thus I am temporarily not accepting large Pull Requests, especially feature ones. If you have good ideas, suggestions, or have discovered bugs, please feel free to submit an issue.

## Why make this [TL;DR]
After learning Unity for a few weeks, I've been looking for a project to practice. As I surfing the Internet, I discovered the [PAL3patch](https://github.com/zhangboyang/PAL3patch) project created by zby and the [OpenPAL3](https://github.com/dontpanic92/OpenPAL3) project created by dontpanic92, which made the re-implementation of a remake for The Legend of Sword and Fairy 3 possible. As for why I chose C#/Unity, there are two reasons: First, Unity has excellent cross-platform support and packaging, and second, Unity provides native IDE support for Mac with M1/M2 chips (Why? I spend about half of my time coding on a Macbook). Although this project barely uses most of Unity's engine features, especially its editor features, since it's almost 100% code-based, it could theoretically be ported to other engines that support C# scripting with minimal effort.

## Dependencies
  - [UnitySimpleFileBrowser](https://github.com/yasirkula/UnitySimpleFileBrowser)
  - [UnityIngameDebugConsole](https://github.com/yasirkula/UnityIngameDebugConsole)
  - [NuGetForUnity](https://github.com/GlitchEnzo/NuGetForUnity)
  - [NLayer](https://github.com/naudio/NLayer) ([MIT](Assets/Resources/NLayer-LICENSE.txt))
  - [ini-parser](https://github.com/rickyah/ini-parser)
  - [Json.NET](https://www.newtonsoft.com/json)


