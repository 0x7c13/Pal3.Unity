# 自动更新手机上的仙三与外传

在 Mac 终端运行：

```sh
./Tools/iOS/deploy.sh
```

默认编译并更新两作，使用当前本地源码（包括尚未提交的修改），读取工程指定的 Unity 版本、游戏版本和 Apple 签名团队，并根据手机当前版本与本地记录自动递增构建号。**手机原有存档、游戏数据和待导入的原版存档保留，安装后不自动启动游戏，不改系统音量。**

## 运行条件

- macOS、完整 Xcode，Xcode 中已登录可用于此工程签名的 Apple 账号。
- Unity Hub 中已安装 `ProjectSettings/ProjectVersion.txt` 对应的 Unity 及 iOS Build Support。
- 手机通过 USB 连接，保持解锁，已信任此电脑并开启开发者模式。
- `ProjectSettings` 中已有正确的 Apple Developer Team ID；也可传 `--team TEAMID`。

主工程可以在 Unity 中打开。脚本在相邻 `workspace/Deployment/auto-ios/` 内创建独立构建工程和缓存，切换作品、修改构建号均只作用于该目录。构建期间请保存完当前源码后再运行，避免同时修改工程文件；检测到源文件变化会停止。缓存目录由本工具管理，请勿在其中手动编辑代码。

手机未连接时会等待，连接后自动继续；同时连接多台手机时必须指定目标。安装过程中若 USB 断连导致命令失败，重新连接后用 `--install-only` 继续，复用上次成功构建。
`--install-only` 安装缓存中上次成功构建的作品；如果上次只构建了一作，这次也只安装这一作。

构建输入包括主仓 `Mods/PAL3/` 和 `Mods/PAL3A/` 的正式插件库。独立工程会清除上一次生成的 `Assets/Resources/Pal3Packs/`，再按作品重新生成。Unity 导出后，脚本会将本次打包报告确认的插件清单与构建前的源码快照比对，缺失或不一致时会在调用 Xcode 前停止。

## 常用命令

```sh
./Tools/iOS/deploy.sh --check                 # 只检查环境和手机连接
./Tools/iOS/deploy.sh --variant PAL3          # 只更新仙三
./Tools/iOS/deploy.sh --variant PAL3A         # 只更新外传
./Tools/iOS/deploy.sh --device 手机UDID       # 指定手机
./Tools/iOS/deploy.sh --build-only            # 仅编译签名（仍连接手机以确定构建号）
./Tools/iOS/deploy.sh --install-only          # 只安装上次成功构建
```

也可使用 `--unity /path/to/Unity`、`--team TEAMID` 和 `--cache /path/to/cache`。缓存必须在主工程之外。同一缓存同一时间只允许一个更新进程。

安装前后会核对手机 `Documents` 中原有文件的相对路径与大小，并读回应用版本。脚本不卸载应用、不清理手机文件，也不复制存档内容作为备份。本地部署工具不打包 `StreamingAssets` 中的原版数据。首次启动找不到数据时，游戏会自动打开系统「文件」，可选择自己的原版游戏文件夹或 ZIP 压缩包。也可通过 Finder 文件共享放入 `PAL3` 或 `PAL3A` 目录。

每轮日志、源码指纹、安装版本和文件核对记录保存在缓存的 `runs/` 子目录。首次导入和构建较慢，后续复用 Unity、IL2CPP 和 Xcode 缓存。脚本不会自动升级游戏显示版本号，显示版本沿用工程的 `bundleVersion`。

## 脚本回归

```sh
python3 -m unittest discover -s Tools/iOS -p 'test_*.py' -v
```

覆盖设备选择、构建号递增、防止降级、存档清单核对、源文件变化检测、重复同步、缓存互斥，以及覆盖安装不会调用启动或卸载命令。完整构建仍需要本机 Unity/Xcode；`--check` 不执行构建或安装。
