# Unity 6.7 升级记录

## 升级范围

- Unity 6000.6.12f1 → 6000.7.0f1。
- URP / Core / Shader Graph 17.6 → 17.7，uGUI 2.6 → 2.7。
- 保留 Unity 自动迁移的 Input System 6.7、Timeline 6.7、Test Framework 1.9、Visual Studio 包及依赖锁定结果。
- 保留编辑器对 Player Settings、Graphics Settings、URP 全局设置、Renderer 和默认 Volume 的序列化迁移。
- Input Actions 自动生成文件仅更新生成器版本标记。
- 升级基线阶段未启用 MetalFX / DLSS / FSR；后续设置与超分实施另见 [实施记录](settings-implementation.md)。最初方案见 [超分与画面设置设计](upscaling-design.md)。

## 必要兼容修复

### 原有渲染比例

旧 URP 资源保存的 Render Scale 为 1，运行时由游戏设置改成 0.75 / 0.5。Unity 6.7 的自动迁移会据此选择 Scaling Mode=None，且 renderScale 的 setter 不会自动打开 Scaling Mode。

因此显式保存主 URP 资源为 Scaling Mode=Upscaling，保留原先的 Auto 普通过滤优先项；没有启用新的超分算法。这样原有渲染比例控制具备继续工作的必要配置。后续时域超分的相机、运动信息和真机验收仍单独实施。

### Android 图标与变体切换

Unity 6.7 为 Android Adaptive Icon 增加可选 Monochrome 层；本机 API 返回的槽位 min/max layerCount 均为 3。旧工具强制两层，会令 Switch Variant 抛异常。

按槽位要求分配纹理数组，保持 Background / Foreground 为两作各自正式图标，额外 Monochrome 留空。未知层数仍报错。已有回归继续验证两作图标匹配、全部六档尺寸和缺失 Foreground 的拒绝行为，并适配第三层槽位。

### 平台兼容性

编辑器将 iOS / tvOS 最低版本从 15.0 迁移为 16.0，本分支保留此结果。因此不能把这次升级视为保持 iOS 15 设备兼容的更新。

不改变两作应用标识符、签名团队或 Android 分发密钥；没有生成新签名身份，没有制作或分发安装包。

## 验证

验证日期：2026-12-11；本机 macOS，Unity 6000.7.0f1。

- 新 worktree 首次完整导入、包解析及 PAL3 编辑器脚本编译通过。
- PAL3 / PAL3A 两套条件分支通过 CodeStyle 格式化及检查。
- 修复后通过 Unity Switch Variant 切换两作，并最终切回 PAL3。
- PAL3A：72 项相关 EditMode 测试通过，0 失败、0 跳过。
- PAL3：72 项相关 EditMode 测试通过，0 失败、0 跳过。
- 覆盖 SettingsPreferenceTests、DisplayPolicyTests、BattleHitFeedbackRulesTests、DisplayFrameRateTests、AndroidAppIconTests。
- 另使用实际 Metal 图形设备和对应本地游戏数据，运行两档抗锯齿下的 EnemyHitFlashBlendsIntoCameraOutputBeforeItIsComposited 渲染回归；不是只用 -nographics 做编译。
- 测试使用 -noaudio 并仅关闭隔离工程音频，结束后恢复原 AudioManager 配置；没有操作系统音量。
- 最初完成 GameCI 基础镜像标签查询；随后补查当前 PR / CD 所需的平台镜像并修正 Library 缓存隔离，见 [CI/CD 兼容性检查](unity-6.7-ci-cd.md)。没有触发远端 CI 或实际跨平台打包。

本地日志和 NUnit XML 留在工作区 workspace/Unity67Upgrade，不纳入仓库。一次性迁移工具放在该目录下的本地验证包中，完成后从工程依赖移除。

## 验证边界

尚未完成完整测试集、两作剧情/小游戏/战斗的完整交互回归，未构建 Android / iOS / Windows / Linux Player，未做手机真机、完整 Shader 变体或性能功耗验收。少量 Metal 渲染回归不能代替这些检查。

本文记录引擎升级基线；此后新增的厂商模块、运动矢量、新设置界面与渲染验证见 [设置与超分实施记录](settings-implementation.md)。

后续已在保留全部未提交改动的情况下 rebase 到 main `c1de43a9`（#116），无文本冲突；自动合并处及两作格式检查通过。上述 Unity 测试记录属于升级基线，不代表对 rebase 后新增的上游代码重新做了完整回归。CI 缓存优化与本轮检查边界见 [CI/CD 检查记录](unity-6.7-ci-cd.md)。
