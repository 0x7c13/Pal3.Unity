# GitHub Actions 发布

工作流合入默认分支后，打开 GitHub 仓库的 **Actions → Release PAL3 and PAL3A → Run workflow**。选择默认分支，输入版本号，例如 `0.84`。工作流会固定触发时的提交，在 10 个构建任务均通过校验后，创建 `v0.84` Release 并上传所有 ZIP 和 `SHA256SUMS.txt`。取消勾选 `publish` 可试跑整套构建、签名和校验，产物在该次运行的 `verified-packages-v0.84` 中下载。

| 平台 | 示例文件 | 架构 |
| --- | --- | --- |
| Windows | `PAL3_v0.84_Windows_x64.zip` | x64 |
| Windows | `PAL3_v0.84_Windows_arm64.zip` | 原生 ARM64 |
| Linux | `PAL3_v0.84_Linux_x86_x64.zip` | x86-64 |
| macOS | `PAL3_v0.84_macOS_universal.zip` | Apple Silicon 和 Intel |
| Android | `PAL3_v0.84_Android.zip` | 同一 APK 支持 ARMv7 和 ARM64 |

问情篇使用 `PAL3A` 前缀。两作合计 10 个 ZIP，所有发布构建均使用 IL2CPP。Windows x64 和 ARM64 在 Windows runner 上分别使用对应的 MSVC 工具链，Linux x86-64 使用 GameCI 的 linux-il2cpp 镜像。各包都附带 `LICENSE`，Android 也附带安装说明。首次启动时使用玩家本地的原版游戏数据。

## 内置插件

本地构建、PR 构建和发布矩阵都通过 Unity 的 `ScenePackEdition` 构建回调加载仓库中的 `Mods/<作品>/`。每个目录包含按作品裁剪的正式 `.pal3pack`、`index.json` 和 `SHA256SUMS`。构建无需访问制作环境。请将更新后的成品、索引、摘要和所需的客户端处理器一起提交。

切换作品并重新编译后，编辑器将本作索引写为 `Assets/Resources/Pal3Packs/<作品>.json`，将每个包写为该目录下的 `<SHA-256>.bytes`，并清除旧作资源。此目录由 Unity 工程自动生成。构建前重新校验源包、作品、版本、依赖、处理器和实际导入内容。发布矩阵启动前，`python3 Tools/Release/package.py check-packs` 会逐作核对包文件集合、SHA-256、作品、插件 ID、版本、名称、说明和处理器条目，并在日志列出各包。可在仓库根目录运行同一命令。构建后根据 Unity 的 BuildReport 核对实际打入的索引、每个包、Shader 和图集。如果增量构建复用了上次的资源，使用 Unity 记录的来源构建 ID 加载原始打包报告并执行同样的检查。若来源报告已被清理，请使用 Clean Build 重建。批处理构建校验成功后写出 `build/Pal3Packs/<作品>.json`。CI/CD 会在上传或签名前将它与仓内索引逐字节比对，缺失或不一致时停止。日志中的 `[ScenePackEdition]` 记录作品、校验包数和打入包数。可运行 EditMode 测试 `ScenePackEditionTests` 检查当前作品的内置包加载与默认启用状态。

## README 下载入口

中英文 README 的版本标签和跳转页由 GitHub Pages 托管。发布工作流在正式 Release 公开后调用 `download-pages.yml`，用同一份最新正式版清单生成两种语言的标签、10 个 ZIP 入口和 SHA-256 校验入口。点击标签会跳到 GitHub 上带版本号的原始 ZIP，浏览器未自动下载时可点击页面上的文件名。试跑不会部署。

仓库的 Pages 发布源选择 **GitHub Actions**，`github-pages` 环境允许从 `main` 部署。生成器或下载页工作流合入 `main` 时会自动初始化或刷新站点。若附件缺失、版本不一致或地址异常，生成器会停止，线上保留上次成功部署的内容。排查后可在 **Actions → Release download pages → Run workflow** 选择 `main` 刷新，无需重新打包。手动在 GitHub 发布或更换最新版时也可用这个入口。

本地可运行 `python3 -m unittest discover -s Tools/Release -p 'test_download_pages.py'` 检查两份 README 与下载页的对应关系。

## 首次配置

在仓库的 **Settings → Secrets and variables → Actions** 配置以下 Secrets。二进制文件和 `.p8` 转成单行 Base64 后存入对应 Secret。

| Secret | 内容 |
| --- | --- |
| `UNITY_EMAIL`、`UNITY_PASSWORD` | GitHub runner 直接用现有 Unity 账号激活 Unity Personal seat。 |
| `ANDROID_KEYSTORE_BASE64` | 已分发版本使用的 `pal3-distribution` JKS |
| `ANDROID_STORE_PASSWORD`、`ANDROID_KEY_PASSWORD` | JKS 和别名的密码 |
| `APPLE_ASC_KEY_BASE64`、`APPLE_ASC_KEY_ID`、`APPLE_ASC_ISSUER_ID` | 既有 Apple 团队 `4997CKN8MT` 的 App Store Connect 团队 API Key、Key ID 和 Issuer ID。密钥用于 Apple 公证服务。 |
| `MACOS_DEVELOPER_ID_P12_BASE64`、`MACOS_DEVELOPER_ID_P12_PASSWORD` | 原团队 `4997CKN8MT` 签发的 Developer ID Application 证书、私钥与中间证书的 PKCS#12，以及对应导出密码。工作流核对证书 SHA-256、团队和应用标识。 |

在首次试跑中，检查两个 macOS 包通过 Developer ID、公证票据和 Gatekeeper 校验，并用两个 Android ZIP 覆盖更新旧版。Android `versionCode` 为 `主版本 × 100000 + 次版本 × 1000 + 补丁版本`，例如 `0.83` 对应既有 `83000`，`0.84.1` 对应 `84001`。发布时用递增版本号。

检查失败的构建日志后，可以重跑失败的任务。若在上传 Release 附件时失败，同一提交可继续上传其工作流草稿。工作流会核对 ZIP、SHA-256 以及完整附件清单，再公开 Release。

## 构建缓存

`cache_library` 默认开启，复用各作品／宿主系统与架构／平台／后端／Unity 与包版本组合的导入资源和脚本程序集。更换版本或依赖会冷启动；原生编译中间产物不在这份缓存中。关闭该项可排查导入缓存问题。

`cache_unity_installation` 默认关闭。开启后，macOS 复用完整 Editor 与 Universal IL2CPP 模块，Windows x64 和 ARM64 共用官方安装包下载缓存；每次仍检查安装完整性或安装包 Authenticode 签名。Windows 安装包在安装前保存，安装后立即删除以释放构建磁盘空间。两个作品可以共享同一宿主／架构／版本与模块组合的工具链缓存，项目导入缓存仍独立。

先查看每个 job 的 **Cache and build timings** 汇总，再决定是否开启大型安装缓存。汇总区分精确／前缀命中、未命中和跳过，列出阶段耗时与未压缩目录大小；缓存上传耗时也会计入相应阶段。仓库默认缓存额度为所有分支共享的 10 GB，启用所有缓存不能保证全部条目常驻，需观察实际命中率与净耗时。功能分支试跑写入的缓存不能反向提供给 main；下一次在 main 发布可能仍需冷启动。

缓存保存与正式签名分开执行，上传失败不会阻止发布。缓存中不保存许可证、签名密钥、临时钥匙串或安装包产物。缓存 key 不可变：若某个安装缓存损坏，流程会修复当前运行，但不会覆盖旧 key；在 Actions 缓存页面删除对应条目，或升级 key 前缀后再运行。

Windows 脚本 `build-windows.ps1` 通过 `-Platform Windows_x64` 或 `-Platform Windows_arm64` 选择目标，支持 `-Phase Prepare`（下载与验签）、`-Phase Build`（安装、清理、激活与构建）；不传 Phase 时仍按原入口完整执行。下载准备阶段不读取 Unity 账号密码。
