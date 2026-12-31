<p align="center">
  <img width="128" align="center" src="Assets/Settings/AppIcons/game-icon-PAL3.png">
  +
  <img width="128" align="center" src="Assets/Settings/AppIcons/game-icon-PAL3A.png">
</p>
<h1 align="center">
  Pal3.Unity
</h1>
<p align="center">
  <<仙剑奇侠传三>>和<<仙剑奇侠传三外传：问情篇>>C#/Unity实现
</p>
<p align="center">
  简体中文 | <a href="README.en-US.md">English</a>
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

# 简介
这是一个使用C#/Unity重新实现的仙剑奇侠传三以及仙剑奇侠传三外传的开源项目（注意：不是移植，是重写）。实现方式为重写游戏逻辑和加载读取利用原始游戏资源并按照原始游戏的运行方式和效果进行的重新实现，具体实现方法请阅读源代码。

注意：仙剑奇侠传三以及仙剑奇侠传三外传属于原上海软星作品，版权属于软星科技以及大宇公司所有，本项目不包含任何仙剑奇侠传三以及仙剑奇侠传三外传的游戏本体数据。本项目遵循GPL-3.0协议，但仅限于此项目的代码，任何与仙剑奇侠传三或者外传有关的图片，音视频，游戏数据均不在此范围，任何未经版权方许可的情况下使用仙剑奇侠传三或者外传游戏数据进行商业行为都是违法的。

## Release Status

点击版本标签下载对应平台的 ZIP 包。 [发布记录](https://github.com/0x7c13/Pal3.Unity/releases) · [SHA-256 校验值](https://0x7c13.github.io/Pal3.Unity/SHA256SUMS.html)

| 游戏版本 | Windows x64 | Windows ARM64 | Linux x64 | macOS | Android |
| --- | :---: | :---: | :---: | :---: | :---: |
| 仙剑奇侠传三 | [![PAL3 Windows x64](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Windows_x64.html) | [![PAL3 Windows ARM64](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Windows_arm64.html) | [![PAL3 Linux x64](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Linux_x86_x64.html) | [![PAL3 macOS](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_macOS_universal.html) | [![PAL3 Android](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3_Android.html) |
| 仙剑奇侠传三外传：问情篇 | [![PAL3A Windows x64](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Windows_x64.html) | [![PAL3A Windows ARM64](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Windows_arm64.html) | [![PAL3A Linux x64](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Linux_x86_x64.html) | [![PAL3A macOS](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_macOS_universal.html) | [![PAL3A Android](https://0x7c13.github.io/Pal3.Unity/download-zh.svg)](https://0x7c13.github.io/Pal3.Unity/PAL3A_Android.html) |

## 如何运行项目
使用 [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) 指定的 Unity 版本打开项目。项目使用 Unity 6.7 / URP 17.7 Forward+，iOS 最低版本为 16。

因为项目本身不含有仙剑奇侠传三或仙剑奇侠传三外传的游戏数据，所以你需要持有一份仙剑三或外传的游戏原始文件（Steam或者方块游戏获得皆可）。
  - 第一次打开 Unity 项目之后，双击选择 `Scenes/Game` 作为当前场景，然后点播放键即可。浏览资源使用菜单 `PAL3 / PAL3A → Resource Browser`，无需进入 Play Mode。
  - 第一次打开的时候会自动弹出文件夹选择窗口，请选择当前电脑上仙剑奇侠传三（或者外传）的安装文件夹即可。
  - 如果你在Steam获取的游戏是繁体中文版的，游戏中的文字会出现乱码，请在游戏设置里选择繁体中文版，然后重启游戏后即可生效。

### 自定义过场视频

两作的剧情和动画鉴赏优先播放原版 BIK（包括 `movie.cpk` 和 `movie_end.cpk` 内的影片）。缺少对应 BIK 时，将同名视频放进游戏数据的 `movie/` 目录或其子目录即可。例如，缺少 `Pal3op.bik` 时，游戏先尝试 `Pal3op.webm`，再尝试 `Pal3op.mp4`。文件名匹配忽略大小写。建议使用 WebM（VP8）或 MP4（H.264），播放能力取决于设备和解码器。战斗影片仍使用 BIK。

## 画面设置

帧率默认“跟随屏幕”。30／60 帧为基础选项，其他档位按当前设备与显示器能力生成；移动端的高刷档位须能按屏幕刷新周期呈现，例如只有 60／120Hz 模式的 Android 手机不会显示 90 帧。30／60 是基础上限，必要时向下适配：仅有 90Hz 模式时，60 帧上限适配为 45 帧。切换显示器、恢复前台或屏幕模式变化后会重新适配，不会覆盖已保存的用户选择。旧设置无法直接满足时，菜单会显示当前适配目标；目标帧率不保证实际运行帧率，省电与温控限制仍由系统决定。

桌面端跟随窗口所在显示器的当前系统刷新率，不修改系统分辨率或刷新率。桌面默认开启垂直同步：未保存 `VSyncCount` 键的已有安装也采用新默认，显式保存的关闭选项继续保留。垂直同步与帧率上限无法同时满足时使用软件限帧，并在菜单中说明。手机的同步由系统管理。选择自定义清晰度可手动调整渲染比例，界面仍使用原生分辨率。Android 的普通缩放和 FSR 1 还提供动态档，可根据持续帧率调整场景渲染比例。

## 编辑器工具

通过 Unity 菜单 `PAL3 / PAL3A` 打开，无需进入 Play Mode；首次使用时选择对应作品包含 `basedata/` 的原版数据目录。

- **Battle Editor**：配置并测试战斗，支持随机示例、预设、暂停／单步和重放，测试结果不写入剧情进度。
- **Mini Game Editor** 支持调整参数、固定随机种子、暂停、单步和重开。奖励、金钱及角色变化只作用于沙盒。
- **Resource Browser**：索引、搜索和预览贴图、模型、场景、脚本等资源，支持导出原始文件及解析数据，原版数据只读。

## 如何在终端设备上运行游戏
  - 在打包后的运行时，第一次游戏启动的时候，游戏会搜索 [Application.persistentDataPath](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html) 目录或者 [StreamingAssets](https://docs.unity3d.com/6000.0/Documentation/Manual/StreamingAssets.html) 目录来检测游戏数据是否存在。在桌面版本的游戏中，如果未能检测到原始游戏的数据文件，游戏则会弹出文件夹选择窗口，请选择当前设备上原游戏安装文件的根目录即可。
  - iOS 未找到可用数据时会自动打开系统「文件」。请选择自己持有的原版游戏数据文件夹，或仅包含一部作品的 ZIP 压缩包。文件夹应直接包含 `basedata/`、`music/`、`scene/` 等目录。ZIP 也可在外层包含作品目录。导入时请留出临时副本和解压所需的空间。取消或选错后，轻触屏幕可重新搜索并选择。
  - 也可通过 Finder 文件共享等方式将完整游戏目录复制到应用的 [Application.persistentDataPath](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html) 下。仙剑三目录名为 `PAL3`，外传为 `PAL3A`，例如 `PAL3/basedata/basedata.cpk`。

## 如何切换仙剑奇侠传三/仙剑奇侠传三外传
两部游戏版本在项目中的切换是靠 [Custom scripting symbols](https://docs.unity3d.com/6000.0/Documentation/Manual/CustomScriptingSymbols.html) 实现的，PAL3对应仙剑奇侠传三，PAL3A对应仙剑奇侠传三外传。我在Unity编辑器菜单栏里面加了一个快捷按钮可以一键切换（菜单栏->Pal3->Switch Variant->PAL3A），切换之后对应的游戏文件夹也自动的从PAL3转换成PAL3A。切换的过程中，包括Symbol，图标和应用程序名在内的所有名称和标示都会由PAL3变为PAL3A。

## 旧版卡通渲染截图
![PAL3 卡通渲染+光影](Screenshots/PAL3_ToonShading_Lighting.png?raw=true)
![PAL3A 卡通渲染+光影](Screenshots/PAL3A_ToonShading_Lighting.png?raw=true)
![PAL3 卡通渲染+光追](Screenshots/PAL3_ToonShading_RayTracing.png?raw=true)

## 按键以及操作
  - 鼠标键盘：鼠标左键点击操作人物行走方向（键盘方向键也可以），AD控制镜头旋转，空格与周边附近的物品或者NPC交互（也是跳跃键），短按 M 开关全景地图，长按 M 收放小地图，N 打开御剑地图，U键或ESC键打开状态与系统菜单，Tab键切换角色（迷宫中）。
  - 手柄：左摇杆控制人物行走，左右拨动右摇杆或按住 LB / RB（PS L1 / R1、NS L / R）旋转视角，下方键（Xbox A / NS B）交互和确认，右侧键（Xbox B / NS A）返回，短按 Select（Xbox View / PS 分享或创建 / NS −）开关全景地图，长按收放小地图，按下右摇杆（R3）打开御剑地图，Start 打开主菜单，迷宫中按 LT / RT（PS L2 / R2、NS ZL / ZR）切换上一位 / 下一位领队。
  - 战斗手柄操作：用左摇杆或十字键选择指令，松开后仍可确认。按左侧键（Xbox X / NS Y）回到「击」，按上方键（Xbox Y / NS X）重复上次行动。仙剑三读条期间可以提前按上方键或键盘 R，下一位手动角色会重复一次自己的上次行动。按 Start 停止本队自动战斗，部分队员自动时也可使用。用左右肩键（L1/R1 或 LB/RB）循环选择可用指令。仙剑三中，景天的魔剑技可用时，按左扳机（L2 / LT / ZL）选中「魔」，再按确认键施放。问情篇中，南宫煌解锁五灵轮后，按左扳机展开并选中「化」，用左右肩键切换「化」和五种灵气，按确认键施放，按返回键回到「击」。
  - 触屏：左侧拖动控制行走，右侧点按交互、拖动旋转视角。点罗盘切换小地图，点小地图打开全景地图。点头像打开菜单，长按头像切换领队。

## 项目进度以及路线图
两作已接入主线剧情、大部分迷宫机关与剧情特效。剧情战斗、队伍成长、背包、装备和存读档均已接入正式流程。仙三的魔剑养成、当铺、鉴宝、打苍蝇、宿营、滑雪和行船，以及问情篇的合成、冶炼和捉鬼均可使用。两作从新游戏到结局的连续通关、分支和各平台发行构建仍在验收。

状态、物品、装备、仙术、队列、系统及交易等菜单使用两作原版 UI 资源，按 800×600 逻辑画布等比适配安全区域。鼠标与触屏选择后用明确的操作按钮执行；手柄方向键／摇杆移动焦点，LB／RB 切换菜单，LT／RT 切换成员。选中可用道具或可穿戴装备后，按手柄下方键或 Enter 即可使用或穿戴。物品页提供合成制作入口，读档菜单支持导入当前作品的原版 `.arc` 和复刻版 `.save` 存档（支持分享的存档文件、批量选择及文件夹；导入写入空槽并跳过重复项，不覆盖现有存档）。

系统页可新建存档或核对最近三个手动存档。读档与覆盖列表默认按编号排列，点击排序按钮、按空格或按手柄左侧键（Xbox X / NS Y）可切换为最新优先。手动档编号为 01–99，问情篇的 98 号保留给通关档。自动档不能手动覆盖。

商店支持跨分类批量出售。用「加入清单」、空格或手柄左侧键选取物品，点击清单、按 F2 或按手柄上方键核对。可在清单内用加减按钮或左右方向键调整数量，减到零即移出，确认出售后统一结算。

两作原版注册表中的 166／205 种剧情指令均已建模并接入执行路径。原版空处理保持无副作用，问情篇原版无法运行的遗留窗口入口会记录诊断并安全返回。

### 开发与回归

- 在游戏调试控制台输入 `Script.Trace true` 可查看脚本编号、指令偏移和 JSON 参数。用 `Script.Trace false` 关闭。追踪默认关闭，警告和异常仍会记录。
- 在仓库根目录运行 `dotnet test Tests/Core.Tests` 检查脚本协议、模型颜色和 BMP 贴图，运行 `dotnet test Tests/MiniGames.Tests` 检查小游戏规则。两条命令默认测试仙三，追加 `-p:GameVariant=PAL3A` 可测试问情篇。无需 Unity 或原版数据，详见 [CI 说明](.github/CI.md)。
- 小游戏按 `MiniGames/Runtime/<玩法>` 拆分，剧情接入位于 `MiniGames/Integration`。小游戏和菜单按已知路径读取资源，战斗保留场景索引。

## 如何贡献？
修改自有 C# 代码后，使用 `global.json` 指定的 .NET SDK，在工程根目录执行：

```sh
dotnet run --project Tools/CodeStyle --
dotnet run --project Tools/CodeStyle -- --check
```

格式工具以纯 .NET 实现，无需 Python、Unity 或游戏数据。它使用 Roslyn、`.editorconfig` 和固定版本的 StyleCop 布局规则，检查空格、缩进、函数／成员间空行及多条语句分行。默认只应用改动行及删除边界上的格式修正，保留其他行的既有格式；显式路径或 `--all` 可检查整个文件。工具分别检查 PAL3／PAL3A 条件分支；StyleCop 仅用于开发工具，不进入 Unity 工程。PR 的 `Code style` 工作流先运行 `dotnet test Tools/CodeStyle.Tests`，再执行相同格式检查。更多命令见[工具说明](.github/CodeStyle.md)。格式检查通过后仍需运行相关 Unity 测试；ShaderLab／HLSL 由人工整理并验证。

暂时不接受大规模的 Pull Request，尤其是新增功能。如果您有想法、建议或发现了 Bug，欢迎提交 Issue 或加入交流群讨论。
另外您还可以参考这个项目解析视频：https://www.bilibili.com/video/BV1Pr4y167sF

## 为什么要做这个？[TL;DR]
学了几周Unity之后，一直想找项目练手，一开始自己尝试做了一下新仙剑的第一关，大概了解了RPG游戏的制作流程，后因机缘巧合发现了zby大佬的[PAL3patch](https://github.com/zhangboyang/PAL3patch)项目以及dontpanic92大佬的[OpenPAL3](https://github.com/dontpanic92/OpenPAL3)项目，所以给技术上实现仙三复刻带来了可能。至于为什么选择C#/Unity？选择Unity的原因有两点，第一是Unity对全平台全端的支持和打包做的很好很方便，第二个是Unity提供Mac上arm64原生IDE支持（我大概有一半时间是在Mac上写代码的）。当然其实本项目的实现几乎没有用到Unity引擎的大部分功能，特别是编辑器功能，因为几乎是100%纯代码实现的，所以其实理论上不需要花太大的代价就可以把本项目移植到其他支持C#脚本的引擎中。

## 社区
  - 仙剑三（及外传）复刻版讨论群：252315306
  - 仙剑三（及外传）复刻版开发群：330680869

## 项目依赖
  - [UnitySimpleFileBrowser](https://github.com/yasirkula/UnitySimpleFileBrowser)
  - [UnityIngameDebugConsole](https://github.com/yasirkula/UnityIngameDebugConsole)
  - [NuGetForUnity](https://github.com/GlitchEnzo/NuGetForUnity)
  - [NLayer](https://github.com/naudio/NLayer) ([MIT](Assets/Resources/NLayer-LICENSE.txt))
  - [ini-parser](https://github.com/rickyah/ini-parser)
  - [Json.NET](https://www.newtonsoft.com/json)

