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

## 最新 PR 编译状态

CI 仅在 Pull Request 上运行；以下徽章显示各工作流最近一次 PR 构建的状态。点击徽章可查看对应的 PR 构建记录。

| 游戏版本                 | Windows | Linux | MacOS | Android | iOS |
|-------------------------|---------|-------|-------|---------|-----|
| 仙剑奇侠传三 | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3-mono-windows.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3-mono-windows.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3-mono-linux.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3-mono-linux.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3-mono-macos.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3-mono-macos.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3-mono-android.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3-mono-android.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3-mono-ios.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3-mono-ios.yml?event=pull_request" alt="PR build status" /></a> |
| 仙剑奇侠传三外传：问情篇 | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3a-mono-windows.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3a-mono-windows.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3a-mono-linux.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3a-mono-linux.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3a-mono-macos.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3a-mono-macos.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3a-mono-android.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3a-mono-android.yml?event=pull_request" alt="PR build status" /></a> | <a style="text-decoration:none" href="https://github.com/0x7c13/Pal3.Unity/actions/workflows/build-pal3a-mono-ios.yml?query=event%3Apull_request"><img src="https://img.shields.io/github/actions/workflow/status/0x7c13/Pal3.Unity/build-pal3a-mono-ios.yml?event=pull_request" alt="PR build status" /></a> |

## 如何运行项目
使用 [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) 指定的 Unity 版本打开项目。项目使用 Unity 6.7 / URP 17.7 Forward+，iOS 最低版本为 16。

因为项目本身不含有仙剑奇侠传三或仙剑奇侠传三外传的游戏数据，所以你需要持有一份仙剑三或外传的游戏原始文件（Steam或者方块游戏获得皆可）。
  - 第一次打开 Unity 项目之后，双击选择 `Scenes/Game` 作为当前场景，然后点播放键即可。浏览资源使用菜单 `PAL3 / PAL3A → Resource Browser`，无需进入 Play Mode。
  - 第一次打开的时候会自动弹出文件夹选择窗口，请选择当前电脑上仙剑奇侠传三（或者外传）的安装文件夹即可。
  - 如果你在Steam获取的游戏是繁体中文版的，游戏中的文字会出现乱码，请在游戏设置里选择繁体中文版，然后重启游戏后即可生效。
  - 过场动画可直接使用原版 Bink 资源，无需 FFmpeg 转码，准备方式见[过场动画](#过场动画)。

## 画面设置

帧率默认“跟随屏幕”。30／60 帧为基础选项，其他档位按当前设备与显示器能力生成；移动端的高刷档位须能按屏幕刷新周期呈现，例如只有 60／120Hz 模式的 Android 手机不会显示 90 帧。30／60 是基础上限，必要时向下适配：仅有 90Hz 模式时，60 帧上限适配为 45 帧。切换显示器、恢复前台或屏幕模式变化后会重新适配，不会覆盖已保存的用户选择。旧设置无法直接满足时，菜单会显示当前适配目标；目标帧率不保证实际运行帧率，省电与温控限制仍由系统决定。

桌面端跟随窗口所在显示器的当前系统刷新率，不修改系统分辨率或刷新率。桌面默认开启垂直同步：未保存 `VSyncCount` 键的已有安装也采用新默认，显式保存的关闭选项继续保留。垂直同步与帧率上限无法同时满足时使用软件限帧，并在菜单中说明。手机的同步由系统管理。渲染分辨率保留手动缩放，UI 仍使用原生分辨率；没有自动清晰度调整。

## 编辑器工具

通过 Unity 菜单 `PAL3 / PAL3A` 打开，无需进入 Play Mode；首次使用时选择对应作品包含 `basedata/` 的原版数据目录。

- **Battle Editor**：配置并测试战斗，支持随机示例、预设、暂停／单步和重放，测试结果不写入剧情进度。
- **Resource Browser**：索引、搜索和预览贴图、模型、场景、脚本等资源，支持导出原始文件及解析数据，原版数据只读。

## 如何在终端设备上运行游戏
  - Mac 上可运行 `./Tools/iOS/deploy.sh` 自动编译、签名并覆盖更新已连接 iPhone 上的两作，保留存档与待导入文件，安装后不自动启动。环境要求、断连后继续安装及单独更新某一作的用法见 [iOS 自动更新工具](Tools/iOS/README.md)。
  - 在打包后的运行时，第一次游戏启动的时候，游戏会搜索 [Application.persistentDataPath](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html) 目录或者 [StreamingAssets](https://docs.unity3d.com/6000.0/Documentation/Manual/StreamingAssets.html) 目录来检测游戏数据是否存在。在桌面版本的游戏中，如果未能检测到原始游戏的数据文件，游戏则会弹出文件夹选择窗口，请选择当前设备上原游戏安装文件的根目录即可。
  - 如果上一步未成功，请拷贝整个仙剑奇侠三（或者外传）原游戏目录到 [Application.persistentDataPath](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html) 下即可。注意：如果自行拷贝游戏数据至这个目录的话，如果是仙剑三，文件夹的名称必须为PAL3，如果是仙剑三外传，文件夹名必须为PAL3A。iOS设备请使用iTunes将文件夹共享给游戏应用（这个位置就是persistentDataPath所在的地方）或者在编译时自行打包游戏原始数据到StreamingAssets文件夹下也可。

## 过场动画

两作均支持直接播放原版 Bink（`.bik`）过场。请保留对应原版游戏数据目录中的视频归档及目录结构：

```text
movie/
├── movie.cpk
└── movie_end.cpk
```

首次启动时选择包含 `basedata/`、`scene/` 和 `movie/` 的游戏数据根目录；向移动设备拷贝游戏数据时，也一并保留 `movie/`。游戏会直接读取归档内的原版视频，无需解包、转为 MP4／WebM，或安装 FFmpeg。两作应分别使用各自的原版游戏数据。

## 如何切换仙剑奇侠传三/仙剑奇侠传三外传
两部游戏版本在项目中的切换是靠 [Custom scripting symbols](https://docs.unity3d.com/6000.0/Documentation/Manual/CustomScriptingSymbols.html) 实现的，PAL3对应仙剑奇侠传三，PAL3A对应仙剑奇侠传三外传。我在Unity编辑器菜单栏里面加了一个快捷按钮可以一键切换（菜单栏->Pal3->Switch Variant->PAL3A），切换之后对应的游戏文件夹也自动的从PAL3转换成PAL3A。切换的过程中，包括Symbol，图标和应用程序名在内的所有名称和标示都会由PAL3变为PAL3A。

## 旧版卡通渲染截图
![PAL3 卡通渲染+光影](Screenshots/PAL3_ToonShading_Lighting.png?raw=true)
![PAL3A 卡通渲染+光影](Screenshots/PAL3A_ToonShading_Lighting.png?raw=true)
![PAL3 卡通渲染+光追](Screenshots/PAL3_ToonShading_RayTracing.png?raw=true)

## 关于特效和卡通渲染
两作首次运行时默认使用「卡通与实时光影」。可在「游戏设置 → 画风」切换为 URP 原版画风，重启后生效。两档都使用仓库内的 shader，运行时从玩家本地读取原版游戏资源。

「游戏设置 → 画面与特效设置」提供接触阴影、角色光照、增强夜景火光和火光投影四个独立开关，在卡通画风中即时生效。接触阴影和火光投影在桌面设备默认开启，手持设备可按需开启。夜景火光使用暖色灯光与冷色环境底色。火光投影也适用于暗色迷宫，桌面默认四盏，控制台可通过 `Settings.ToonFireShadowBudget` 设置 0–4 盏，阴影图集随预算扩容。泛光可以独立开关，默认仅桌面原版画风开启。

上方截图来自旧版卡通渲染。两作已支持的剧情与场景特效由原版数据驱动，运行时读取本地 CPK 的特效组、任务、粒子、贴图和模型，使用自有 URP shader 与 Unity 原生渲染组件。Unity 菜单 `PAL3 / PAL3A → Effect Editor` 可选择作品、播放、检查对象、修改组任务和旧粒子曲线；覆盖资产分别保存到 `Assets/Resources/Effects/PAL3Overrides.asset` 或 `PAL3AOverrides.asset` 后供游戏读取。资源浏览器的特效视图可直接打开 Effect Editor；组 ID `-1` 支持 PAL3／PAL3A 两作传送点。

PAL3 已覆盖当前清单中的 56 个剧情／场景根组，PAL3A 已覆盖 93 个，均由原版数据驱动。传送点按原版圆盘、双光锥及场景参数配色播放。SPar 关键帧、路径、六槽控制器和材质混合独立实现，原始 SPar 字段在编辑器中只读。战斗专用类型由独立战斗会话提供上下文；缺失资源或不支持的输入会给出诊断。

实现所需的代码、Shader 和构建资源均随本仓库提供。运行时读取玩家本地的原版游戏数据；原版数据不随项目分发。

## 按键以及操作
  - 鼠标键盘：鼠标左键点击操作人物行走方向（键盘方向键也可以），AD控制镜头旋转，空格与周边附近的物品或者NPC交互（也是跳跃键），M键打开大地图，U键或ESC键打开状态与系统菜单，Tab键切换角色（迷宫中）。
  - 手柄：左摇杆控制人物行走，右摇杆控制镜头旋转，下方键（Xbox A / NS B）交互和确认，右侧键（Xbox B / NS A）返回，菜单和选择按钮对应大地图和系统菜单，LB/RB切换上一个/下一个角色（迷宫中）。
  - 战斗手柄操作：用左摇杆或十字键选择指令，松开后仍可确认。按左侧键（Xbox X / NS Y）回到「击」，按上方键（Xbox Y / NS X）重复上次行动。按 Start 停止本队自动战斗，部分队员自动时也可使用。用左右肩键（L1/R1 或 LB/RB）循环选择可用指令。仙剑三中，景天的魔剑技可用时，按左扳机（L2 / LT / ZL）选中「魔」，再按确认键施放。
  - 触屏：仅在有触摸屏的手持设备上才会启用，虚拟摇杆控制行走，交互键互动。

## 项目进度以及路线图
仙剑奇侠传三以及仙剑奇侠传三外传的剧情部分已经全部完成，两部游戏都可以完整地从头玩到尾体验一遍剧情。两部游戏中的迷宫机关也基本全部实现，剧情中出现的大部分特效也已经重新实现。独立 Battle Editor 提供两作战斗的配置、运行、原版规则与表现及回放测试入口；正式接战、队伍成长、背包装备和存读档已接入游戏流程。魔剑养成、合成冶炼、当铺、鉴宝、打苍蝇、宿营、滑雪、行船及问情篇捉鬼也已接入，提供键鼠、手柄和触屏操作。两作的完整流程和正式构建仍在持续验收。

状态、物品、装备、仙术、队列、系统及交易等菜单使用两作原版 UI 资源，按 800×600 逻辑画布等比适配安全区域。鼠标与触屏选择后用明确的操作按钮执行；手柄方向键／摇杆移动焦点，LB／RB 切换菜单，LT／RT 切换成员。选中可用道具或可穿戴装备后，按手柄下方键或 Enter 即可使用或穿戴。物品页提供合成制作入口，读档菜单支持导入当前作品的原版 `.arc` 和复刻版 `.save` 存档（支持分享的存档文件、批量选择及文件夹；导入写入空槽并跳过重复项，不覆盖现有存档）。两作均支持 99 个手动存档槽，按十组浏览，另有独立自动存档；点击分组可直接跳转，问情篇保留删除模式。交易数量可通过大按钮和滑条选择。

Unity 菜单 `PAL3 / PAL3A → Mini Game Editor` 提供小游戏独立测试窗口，无需打开游戏场景或进入 Play Mode。可选择原版数据、调整参数、固定随机种子、暂停／单步和重开；使用独立沙盒显示奖励、金钱及角色变化。玩法按 `MiniGames/Runtime/<玩法>` 拆分，正式剧情接入位于 `MiniGames/Integration`。

两作原版注册表中的166／205种剧情指令均已建模并接入执行路径，控制台按作品提供对应入口。原版空处理保持无副作用；问情篇原版无法运行的遗留窗口入口会记录诊断并安全返回。完整主线、结局分支和发行构建仍需连续验收。

## 如何贡献？
修改自有 C# 代码后，使用 `global.json` 指定的 .NET SDK，在工程根目录执行：

```sh
dotnet run --project Tools/CodeStyle --
dotnet run --project Tools/CodeStyle -- --check
```

格式工具以纯 .NET 实现，无需 Python、Unity 或游戏数据。它使用 Roslyn、`.editorconfig` 和固定版本的 StyleCop 布局规则，检查空格、缩进、函数／成员间空行及多条语句分行。默认只应用改动行及删除边界上的格式修正，保留其他行的既有格式；显式路径或 `--all` 可检查整个文件。工具分别检查 PAL3／PAL3A 条件分支；StyleCop 仅用于开发工具，不进入 Unity 工程。PR 的 `Code style` 工作流先运行 `dotnet test Tools/CodeStyle.Tests`，再执行相同格式检查。更多命令见[工具说明](Tools/CodeStyle/README.md)。格式检查通过后仍需运行相关 Unity 测试；ShaderLab／HLSL 由人工整理并验证。

因为项目还处于早期实现过程中，很多系统还没有实现，暂时不接受比较大的Pull request，特别是feature类型，如果您有好的想法，意见或者发现了Bug请欢迎提交issue或者加入交流群与我讨论。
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

