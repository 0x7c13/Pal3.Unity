# 超分与画面设置设计

状态：原始设计提案；首轮实现已落地。实际行为、与提案的差异和验证边界见 [实施记录](settings-implementation.md)。人物配音隐藏；战斗选项为“开启战斗”，关闭后自动胜利并跳过战斗。

## 目标和范围

两作共用一套画面策略，通过 Unity 6.7 / URP 17.7 的 Upscaler Framework 接入后端。3D 场景可以降分辨率重建，菜单、文字和 HUD 保持输出分辨率。优先覆盖 macOS、iOS、Windows 和 Android；Linux 保留 STP / FSR1 / 普通缩放路径。

首期不做帧生成、神经纹理压缩或基于温度自动变更渲染比例。不得把“自动选择算法”描述为“自动调整分辨率”。所有默认算法都需要对应平台实测后才能进入自动名单。

## 玩家看到的设置

现有 800×600 设计画布的“画面与特效”页面已经接近满高，不继续向原页面追加行。把它拆成“显示与清晰度”和“光影与特效”两个子页，沿用原生菜单样式、返回层级、控制器导航和触屏按钮尺寸。

“显示与清晰度”的主要行：

| 行 | 选项 / 显示 | 交互 |
| --- | --- | --- |
| 超分辨率 | 自动（推荐）、原生分辨率、普通缩放、具体可用算法 | 点击进入单选子页，不能靠按钮轮换一长串名称 |
| 清晰度 | 质量、均衡、性能、自定义 | 原生模式隐藏；其他模式显示 |
| 渲染比例 | 自定义时显示 50–100%，步长 5% | 质量档位时显示只读实际比例；从旧设置迁入的低于 50% 值继续保留 |
| 抗锯齿 | 不再提供独立 MSAA 选项 | 全部游戏路径单采样；时域算法承担其自身抗锯齿 |
| 垂直同步 | 沿用现有平台能力限制 | 移动端继续显示“由系统管理” |
| 帧率上限 | 沿用现有可用刷新率和自动策略 | 与超分独立 |
| 当前状态 | 例如“MetalFX 时域 · 1707×960 → 2560×1440” | 只读，依据实际运行状态更新 |

页面布局建议：顶部标题 y=47；六行主设置分别 y=90、148、206、264、322、380，行高 44；状态行 y=432；返回 y=484。算法子页采用分页列表，每页最多五项，保留当前选择和返回时焦点。长名称使用中文短名，如“MetalFX（时域）”，不挤压按钮高度。

算法选择页始终保留“自动”“原生分辨率”“普通缩放”。具体后端只列出当前平台已注册且设备支持的方案；不支持的条目直接隐藏。旧配置保存了不可用后端时，保留存储偏好，但主界面显示实际回退方案。

不提供一个含义模糊的“超分开关”：原生分辨率明确固定 100%；普通缩放明确允许降低分辨率但不做时域重建。切到原生后保留上次的清晰度和自定义比例，切回后恢复。

首期清晰度档统一由游戏定义：质量 2/3、均衡 1/1.7、性能 1/2；百分比是每条边的比例，不是像素数量。旧版默认 75% 作为“自定义 75%”保留。所有后端优先采用 Custom Scaling，使同一档位尽可能对应同一输入尺寸；后端限制导致夹取时显示最终尺寸。暂不向玩家暴露厂商原生 Quality Mode，避免一个档位暗中覆盖比例控制。

锐化放在高级子页，仅对存在明确映射且验证通过的后端显示。分别保存各后端参数；后端没有锐化选项时隐藏，不用额外全屏锐化重复处理。更换算法时不能假定同一数值代表同一锐度。

设置即时应用，返回时保存，与现有菜单一致。输入无效时保留前一次可用计划；后端不可用时沿回退链运行，并显示“所选方案不可用，当前使用……”。保留用户偏好，不能把临时回退写成永久选择。UI 显示的“实际算法”必须反映主游戏相机是否满足条件，不能只读取管线全局名称。

## 自动选择和回退

以下是候选顺序，不是已验证结论：

| 平台 | 候选链 |
| --- | --- |
| macOS / iOS | MetalFX 时域 → STP → MetalFX 空间 → FSR1 → 普通缩放 |
| Windows | 经验证可用的 DLSS / FSR4 / FSR3 / FSR2 → STP → FSR1 → 普通缩放 |
| Android Vulkan | STP → FSR1 → 普通缩放；SGSR 作为后续独立评估项 |
| Android OpenGL ES | FSR1（满足要求时）→ 普通缩放 |
| Linux | STP → FSR1 → 普通缩放，按实际 GPU / API 验证 |

Windows 不能只按品牌字符串选算法：必须通过后端支持检测。FSR4 等算法仍受硬件、驱动限制。安卓 ANF 的设备范围很窄，不作为通用 Android 默认。XeSS 需要独立适配，不进入首期交付范围。

按用户最新决定，桌面自动优先 DLSS → FSR4 / 3 / 2 / 1 → STP；苹果移动设备优先 MetalFX 时域／空间；Android 优先 STP，再回退 FSR1／普通缩放。新安装默认质量档，只选择当前设备支持的后端。对应硬件与运动、透明效果的完整验收仍需继续。帧率受限或 GPU 负载很低时，降采样的总开销可能没有收益，最终默认值必须由真机计时决定。

## 实现边界

1. `UpscalingPreference`：持久化玩家意图，例如 Method、Quality、CustomScale、各后端高级参数、SchemaVersion。枚举用稳定 ID，不能存显示名称或列表序号。
2. `UpscalingCapabilities`：区分未打包、未注册、硬件不支持、相机不符合要求和游戏尚未验收。缓存设备检测，管线创建后再刷新；不能逐帧创建原生后端。
3. `UpscalingPolicy`：纯策略，输入偏好、平台能力和已验收名单，输出候选链、比例、后处理要求与原因。原生比例固定 1；所有游戏路径固定 MSAA=1，旧 MSAA 值只作存储兼容。
4. `UpscalingController`：接在 `RenderingSettingsManager` 之后，统一应用计划，处理主场景、战斗、小游戏的相机切换。等待管线初始化后应用，窗口尺寸改变时更新比例与状态，避免每帧重建管线。
5. `UpscalingRuntimeStatus`：分别报告 requested / selected / camera-effective 状态和真实输入输出尺寸。截图、调试控制台与菜单复用这一份状态。

实际检查的 17.7 API：

- `UniversalRenderPipeline.availableUpscalerIds` 提供注册 ID；不是设备支持列表。
- `UniversalRenderPipeline.SetUpscaler(id)` 返回是否找到 ID；源码没有在此入口验证 `isSupportedOnDevice`，不能把 true 当成硬件支持证据。
- `activeUpscalerName` 是全局选中状态；相机不符合要求时仍可能没有执行该算法。
- `UpscalerRegistry.s_RegisteredUpscalers` 和 `IUpscaler.isSupportedOnDevice` 可用于受控能力适配；集中封装版本依赖，不散落在 UI。
- `UniversalRenderPipelineAsset.GetUpscalerOptions(id)` 提供参数对象。参数可能是资产子对象，运行时必须复制；退出后销毁，不能把用户选择写回工程资源。
- `scalingMode`、优先列表当前为 internal。编辑器生成并校验包含回退链的配置资源，运行时使用公开切换接口；不通过反射修改私有字段，不嵌入或补丁 Unity 包。必要时切换预先制作的配置，但不应每改一个比例就更换整套管线。

后端模块按交付平台包含 `com.unity.modules.metalfx`、`com.unity.modules.nvidia`、`com.unity.modules.amd`。不在本次纯升级中提前引入。配置资产需包含所有可能运行的回退后端和必要资源，验证 Shader stripping 后的正式 Player；编辑器能运行不代表打包后资源仍存在。

`RenderingSettingsManager` 的 renderScale 路径继续负责 3D 比例；产品路径不再使用 `MultisampleAntiAliasing`，避免任何旧设置恢复多采样。既有 `RuntimePipelineAssetSaveGuard` 要扩展为覆盖新增的运行时参数，或者改用完全隔离的运行时资产和参数副本。

## 时域渲染适配

- 自有 Toon / cutout Shader 缺少专用 MotionVectors Pass。补齐对象移动与角色顶点动画的前一帧信息；仅有相机运动矢量不足以表达变形。
- 按主游戏相机核对 Universal Additional Camera Data、后处理、MSAA、camera stacking 和 Allow Dynamic Resolution。官方 6.7 要求时域路径关闭 MSAA、不使用 stacking、关闭 Allow Dynamic Resolution；用 Render Scale 控制比例。
- 传送、读档、镜头瞬切、进入/离开战斗、算法切换和重新创建渲染目标时重置历史。通过公开相机历史重置入口实现并验证第一帧，不能只清自建缓存。
- 火焰、水面、雪、透明粒子和屏幕扭曲需要验证时序与透明响应。STP、FSR2/3、MetalFX 时域可用 reactive mask；需要 Opaque Texture 且 Opaque Downsampling=None，额外带宽也计入性能成本。
- 原版视频和菜单不应被场景超分重建。资源预览、Battle Editor 离屏预览和反射相机按各自输出验证，不能假设主相机配置自动覆盖。
- 本分支保留 PAL3 画布、Forward+ 和普通缩放行为；按最新产品决定移除游戏 MSAA；升级与切换渲染算法分别验收。

## 旧设置迁移

首次读取新 Schema 时，如果存在旧版 ResolutionScale / AntiAliasing，迁成普通缩放 + 自定义旧比例；旧 MSAA 值保留存储兼容，实际采样固定为 1。不要把旧 75% 暗中改成质量档 67%，不要覆盖小于新滑块下限的合法历史值。首次运行的新安装使用自动 + 质量默认值，真机性能与画质仍需验收。

继续使用原存储位置和两作设置边界。不重置存档、产品标识或签名身份。保留旧 key 用于回滚兼容，新版写入明确 SchemaVersion；损坏和未知值回退到合法计划。自动选择不写入设备特定结果，不把 macOS 的可用算法当作 Android 的固定偏好。

## 实施顺序与验收

1. 升级基线：完成 6.7 双变体编译、相关 EditMode 回归；确认原生/75%/50% 普通缩放、UI 尺寸和现有 MSAA。真机图像和 Player 打包作为独立验收。
2. 设置与空间方案：实现策略、持久化迁移、菜单子页、运行状态、FSR1 / MetalFX Spatial。加入无数据策略测试、迁移测试和设置联动测试。
3. 时域基础：先用 STP 验证运动矢量、透明响应与历史重置；两作主流程、战斗、小游戏都通过后再纳入自动名单。
4. 厂商方案：接入 MetalFX Temporal、DLSS 和 FSR；逐平台验收。SGSR / ANF / XeSS 后续单独评估。

必须测：原生 / 空间 / 时域 × 两作；静止、慢转、快转、移动角色、半透明、水面、密集特效、菜单叠加、视频、切场景、读档、战斗进出、改窗口尺寸、失焦恢复。固定场景/输入做重复对照，记录实际算法、尺寸、GPU 帧时间、CPU 帧时间、内存；移动端长时运行记录温度和功耗代理指标。先验收正确性，再决定自动排序。

界面要覆盖手机触控、平板、桌面键鼠和控制器；测试不可用选项原因、切换后焦点、长文本、实际回退提示以及全部设置保存/重启恢复。测试仅静音游戏，不改变系统音量。

## 官方参考

- [URP 超分后端与平台](https://docs.unity.com/en-us/engine/6000.7/manual/cameras/urp/change-resolution-scale-urp/upscaling-introduction)
- [配置、质量模式与 reactive mask](https://docs.unity.com/en-us/engine/6000.7/manual/cameras/urp/change-resolution-scale-urp/upscaling-set-up)
- [相机要求与限制](https://docs.unity.com/en-us/engine/6000.7/manual/cameras/urp/change-resolution-scale-urp/upscaling-requirements)

API 约束另以本机 6000.7.0f1 自带 URP / Core 17.7.0 源码核对，实施时继续以锁定版本为准。
