# GitHub Actions 发布

工作流合入默认分支后，打开 GitHub 仓库的 **Actions → Release PAL3 and PAL3A → Run workflow**。选择默认分支，输入版本号，例如 `0.84`。工作流会固定触发时的提交，在 10 个构建任务均通过校验后，创建 `v0.84` Release 并上传所有 ZIP 和 `SHA256SUMS.txt`。取消勾选 `publish` 可试跑整套构建、签名和校验，产物在该次运行的 `verified-packages-v0.84` 中下载。

| 平台 | 示例文件 | 架构 |
| --- | --- | --- |
| Windows | `PAL3_v0.84_Windows_x64.zip` | x64 |
| Windows | `PAL3_v0.84_Windows_arm64.zip` | 原生 ARM64 |
| Linux | `PAL3_v0.84_Linux_x86_x64.zip` | x86-64 |
| macOS | `PAL3_v0.84_macOS_universal.zip` | Apple Silicon 和 Intel |
| Android | `PAL3_v0.84_Android.zip` | 同一 APK 支持 ARMv7 和 ARM64 |

问情篇使用 `PAL3A` 前缀。两作合计 10 个 ZIP。各包都附带 `LICENSE`，Android 也附带安装说明。首次启动时使用玩家本地的原版游戏数据。

## 首次配置

在仓库的 **Settings → Secrets and variables → Actions** 配置以下 Secrets。二进制文件和 `.p8` 转成单行 Base64 后存入对应 Secret。

| Secret | 内容 |
| --- | --- |
| `UNITY_LICENSE`、`UNITY_EMAIL`、`UNITY_PASSWORD` | 沿用 PR 构建的 Unity 凭据。原生 Windows ARM64 构建通过账户激活 Unity Personal seat。 |
| `ANDROID_KEYSTORE_BASE64` | 已分发版本使用的 `pal3-distribution` JKS |
| `ANDROID_STORE_PASSWORD`、`ANDROID_KEY_PASSWORD` | JKS 和别名的密码 |
| `APPLE_ASC_KEY_BASE64`、`APPLE_ASC_KEY_ID`、`APPLE_ASC_ISSUER_ID` | 既有 Apple 团队 `4997CKN8MT` 的 App Store Connect 团队 API Key、Key ID 和 Issuer ID。密钥需能访问 Developer ID 云签名与 Apple 公证服务。 |
| `MACOS_DEVELOPMENT_P12_BASE64`、`MACOS_DEVELOPMENT_P12_PASSWORD` | 本地签署 Xcode 归档用的现有 Apple Development 身份及导出密码。正式签名由 Apple 的既有 Developer ID 云证书完成。 |

在首次试跑中，检查两个 macOS 包通过 Developer ID、公证票据和 Gatekeeper 校验，并用两个 Android ZIP 覆盖更新旧版。Android `versionCode` 为 `主版本 × 100000 + 次版本 × 1000 + 补丁版本`，例如 `0.83` 对应既有 `83000`，`0.84.1` 对应 `84001`。发布时用递增版本号。

检查失败的构建日志后，可以重跑失败的任务。若在上传 Release 附件时失败，同一提交可继续上传其工作流草稿。工作流会核对 ZIP、SHA-256 以及完整附件清单，再公开 Release。
