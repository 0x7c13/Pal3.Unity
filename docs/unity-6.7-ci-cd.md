# Unity 6.7 CI/CD 兼容性检查

检查日期：2026-12-11。目标版本：`6000.7.0f1 (ea2b73bb28cf)`。覆盖两作十份 PR 构建工作流、Code style 工作流、手动 Release 工作流及本地发布脚本。

## 结论与本次修改

现有构建入口会跟随 `ProjectSettings/ProjectVersion.txt` 使用 6.7；没有发现需要因本次引擎升级继续上调的 Actions / GameCI 版本。当前升级所需的 image version `4` 已配置，不能退回 builder 默认的 `3`。

本次修正了十份 PR 工作流的 Library 缓存：原来只有目标平台的固定 key，且 `Library-` 前缀可以恢复其他作品、Unity 版本或依赖组合的缓存。现在按作品、目标平台、项目版本与包清单哈希隔离，以 commit SHA 保存更新后的导入缓存，恢复时只使用同一组合。旧缓存不再匹配，第一次构建需要重新导入。

编码识别继续暂缓；既有签名身份和发布校验保持不变。

## 后续缓存优化

缓存优化计划经过 agy 审查，按配额、完整性、保存时机与并行写入的反馈修订后获得 PASS，再开始实施：

- CD 的 `cache_library` 默认开启，缓存 DataStore、ArtifactDB、SourceAssetDB、PackageCache、ScriptAssemblies，并兼容可选 Artifacts 目录。DataStore 的锁和 Temp 不进入缓存及大小统计。按作品／OS／宿主架构／发布平台／Mono 或 IL2CPP／Unity 和包清单／提交隔离，不与 PR 缓存混用。它复用导入结果和程序集，不承诺复用原生编译。
- `cache_unity_installation` 默认关闭，提供精确版本的 macOS Editor + Universal IL2CPP 模块缓存，以及 Windows ARM64 官方安装包下载缓存。先记录实际大小和耗时，再决定是否开启，避免在默认共享配额下增加大体积条目造成反复驱逐。
- macOS 缓存恢复后及保存前检查编辑器、模块与可读性；不完整的版本目录交由 GameCI 重装。当前 pin 的内置 macOS 缓存输入没有实际消费路径，因此使用显式 actions/cache。
- Windows 缓存命中仍验签，下载采用临时文件校验后重命名；缓存于安装前保存，安装后清理再构建。保留原激活、归还许可和安装包签名流程。
- Linux Library 保存前修正属主。缓存 restore / save 拆分，构建成功后在签名前保存；上传失败不阻止发布，不把公证抖动变成缓存丢失。
- 四个 .NET job 使用独立 NuGet key，包含各自项目依赖与 SDK，formatter 还包括固定 StyleCop 版本的源码，避免较快任务写入其他任务缺包的不可变缓存。
- Release 与 .NET job 汇总命中类型、阶段耗时及目录大小。容器拉取或编辑器安装与 GameCI 构建合并执行时，计时如实标为整体 Unity 阶段。未做 Docker 镜像缓存、自建 runner 或发布矩阵重构。

完整开关与排障说明见 [发布指南](../Tools/Release/README.md#构建缓存)。新增配置仍需提交后在实际 GitHub runner 上验证冷／热耗时、压缩体积和命中率；没有将估算的安装体积当成实测结果。

双路复审后补齐了此前漏掉的 `Library/DataStore`：本机 6.7 使用 DataStore 保存导入数据，旧的 Artifacts 路径不存在。保存／恢复通过同一 YAML 路径列表生效，大小统计同步纳入数据并排除锁和临时文件；`CDImports-v2` 与旧的索引不完整缓存隔离。

## 依赖逐项检查

| 项目 | 当前配置与结论 |
| --- | --- |
| Unity 版本 | GameCI 自动读取 ProjectVersion；Windows ARM64 脚本同时读取版本和 revision，iOS 本地部署脚本也读取版本，无需再维护一份 6.7 常量。 |
| Unity 包 | manifest 与 lock 已迁移到 URP / Core / Shader Graph 17.7 等 6.7 配套版本；CI 使用提交的清单，不另装旧版 URP。后续改包会自然切换 Library 缓存。 |
| GameCI | `unity-builder@v6.0.0`、CLI `v0.1.77`，检查时两者仍为 GitHub Releases 的 latest；保留明确 pin，不改成漂移的 main。 |
| Linux 容器 | 所有 builder 调用固定 `containerRegistryImageVersion: '4'`。核对所需平台标签的 registry manifest 成功，详见下表。 |
| macOS CD | `macos-26`，显式选择 `/Applications/Xcode_26.6.app`；该路径在 runner 公布清单中存在。使用原生 macOS 编辑器构建 IL2CPP Universal。 |
| iOS | PR 工作流在 Linux 导出 Xcode 工程，不执行签名和设备构建；现有 Release 矩阵不含 iOS。本地部署脚本需要与 6.7 对应的 iOS 模块及 Xcode 26+。项目最低 iOS / tvOS 已迁移为 16.0。 |
| Android | 使用 Unity 6.7 镜像内的配套工具链；JDK 17、NDK r27c（27.2.12479018）、Build Tools 36.0.0、CMake 3.22.1。SDK 配套 Command-line Tools 21.0、Platform Tools 37.0.1。需要安装与 Compile API 匹配的 SDK Platform。没有自定义 Gradle 模板需要手动合并。 |
| Android 外部签名 | Release 的 runner 外部签名脚本已使用 Build Tools 36.0.0，与当前配套版本一致；继续沿用原证书校验和 ZIP 交付，不更换密钥。 |
| Windows ARM64 CD | 继续使用 Windows 2022 + MSVC 和同版本 Unity Editor / IL2CPP support 安装程序；这是原生 Windows 构建，不需要 Linux 的 windows-il2cpp 镜像。 |
| .NET / Java 独立检查 | setup-dotnet 读取 global.json 的 SDK 10.0.403；Java 适配器检查使用 Temurin 17。它们与 Unity 自带的 C# 编译器分别管理，没有因为 6.7 而盲目升级。 |
| GitHub Actions | checkout 7.0.1、cache 6.1.0、upload-artifact 7.0.2、download-artifact 8.0.2、setup-dotnet 6.1.0、setup-python 7.1.0 等现有配置保留。未发现 6.7 专属的升级要求。 |

## 容器标签核对

通过 Docker Registry manifest 元数据查询确认以下标签存在，并包含 linux/amd64 平台；没有拉取完整镜像或执行镜像里的 Unity。

| 标签（均为 unityci/editor） | 对应用途 |
| --- | --- |
| `ubuntu-6000.7.0f1-base-4` | 基础编辑器镜像可用；不能仅凭它推断所有模块可用。 |
| `ubuntu-6000.7.0f1-android-4` | 两作 Android PR / CD。 |
| `ubuntu-6000.7.0f1-ios-4` | 两作 iOS PR 导出。 |
| `ubuntu-6000.7.0f1-mac-mono-4` | 两作 macOS PR 交叉构建；不是正式 Universal CD 的验证替代。 |
| `ubuntu-6000.7.0f1-windows-mono-4` | 两作 Windows PR 和 Windows x64 CD。 |
| `ubuntu-6000.7.0f1-linux-il2cpp-4` | CLI v0.1.77 为当前 Unity 的 StandaloneLinux64 选择的镜像；Release 方法仍显式选择 Mono。 |

`ubuntu-6000.7.0f1-linux-mono-4` 与 Linux 宿主下的 `windows-il2cpp` 标签查询为 404，但当前工作流不需要这两个标签，无需因此改变后端或构建矩阵。

## 验证范围与后续发布门槛

本次完成工作流 YAML 解析、缓存隔离及版本 pin 静态检查、包清单与锁文件一致性检查，以及上面的外部元数据核对。检查过程不启动 Unity，不影响用户正在使用的编辑器。

缓存优化的本地检查还包括 actionlint 1.7.12、PowerShell 7.4.6 解析器（脚本 0 语法错误），以及隔离临时目录中的缓存状态、模块完整性、可选无效软链接和中断阶段汇总验证。agy 实现复查指出的保存前校验阻断发布、软链接误判两处问题已修正，并补查了失败时跳过缓存保存、继续签名的条件。这些检查不执行 Windows 安装包、Unity 激活或真实发布。

工作分支已 rebase 至 `origin/main` 的 `c1de43a9`（包含 #116）；没有文本冲突，自动合并处已复核，升级和设置改动完整保留。合并后 CodeStyle 格式化／检查覆盖 36 个变更 C# 文件与两作分支并通过，未重跑 Unity 游戏回归。

没有触发远端 CI 或发布，因此尚未证明 GitHub runner 上的 Unity 激活、模块安装、所有目标 Shader / 原生插件编译、签名与完整打包均成功。下一次提交 PR 后，应查看两作全部平台构建结果；正式发布前继续执行既有产物检查、固定签名身份核对和真机验收。镜像存在或配置检查通过不能替代实际构建。

## 外部依据

- [Unity 6.7 Android 配套依赖](https://docs.unity.com/en-us/engine/6000.7/manual/platform-specific/android/getting-started/sdksetup/supported-dependency-versions)。JDK / NDK 按 Unity 支持版本选择，不直接追最新版本。
- [Unity 6.7 系统要求](https://docs.unity.com/en-us/engine/6000.7/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements)。
- [GameCI builder v6.0.0](https://github.com/game-ci/unity-builder/releases/tag/v6.0.0)、[CLI v0.1.77](https://github.com/game-ci/cli/releases/tag/v0.1.77) 与[该 CLI 的平台镜像选择代码](https://github.com/game-ci/cli/blob/v0.1.77/src/model/unity/runner/runner-image-tag.ts)。
- [macOS 26 runner 软件清单](https://github.com/actions/runner-images/blob/main/images/macos/macos-26-Readme.md)。托管 runner 会更新，下次发布时仍以实际 job 日志为准。

Registry 查询结果与摘要保留在本地工作区 `workspace/Unity67CiAudit/`，不提交令牌、游戏资源或安装包。
