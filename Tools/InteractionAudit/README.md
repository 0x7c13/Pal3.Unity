# 场景交互扫描

使用主工程的 PlayMode 测试 `Pal3.Game.Tests.NativeMenuPlayTests.AuditInteractionReach`。扫描会反复加载场景和移动主角，请在带有本地游戏数据、禁用音频的独立 QA 工程中运行。工程的 companyName 要以 `Pal3 Native Menus QA` 开头，与其他 NativeMenuPlayTests 一致。

## 运行

先用 Switch Variant 选择作品。将下列变量指向对应的 Unity 编辑器、独立 QA 工程和已有的本地结果目录。在 Unity 进程启动前设置环境变量。每作单独运行并使用不同的输出文件。

```sh
export PAL3_INTERACTION_REPORT="$OUTPUT/pal3.jsonl"
"$UNITY" -projectPath "$QA_PROJECT" -batchmode -noaudio \
  -runTests -testPlatform PlayMode \
  -testFilter Pal3.Game.Tests.NativeMenuPlayTests.AuditInteractionReach \
  -testResults "$OUTPUT/pal3.xml" -logFile "$OUTPUT/pal3.log"
python3 Tools/InteractionAudit/report.py "$PAL3_INTERACTION_REPORT"
```

未设置 `PAL3_INTERACTION_REPORT` 时测试跳过。设置 `PAL3_INTERACTION_ROOMS=q01/bn07,q10/q10` 可限定场景，名称忽略大小写和两侧空白，任一名称不存在都会使测试失败。完整扫描前取消这个变量。输出文件将被覆盖。旧报告缺少完整性标记，需要重新生成。外传验证结束后用 Switch Variant 切回 PAL3。

## 判读结果

先核对 Unity XML 中的运行结果和扫描场景数，再看汇总。可为汇总脚本传入多份报告，追加 `--details` 列出未直接连通的物件、NPC 和可疑触发区。

- 首行记录作品及预期场景数，末行记录完成数。脚本核对每个场景的物件序号、奖励数量和 SCN 中的 NPC 编号。报告截断、漏记、重复、奖励没有站位或检查报错均返回非零值。
- 只有仙三 Q01/SA、Q09/CN13A 和问情篇 M21/1、Q01/1 缺少已知模型或脚本且没有奖励时，才允许标为 `unavailable`。这些场景只核对了 SCN，没有运行场景内检查。
- 问情篇普通宝箱分别检查点击和交互键，交互键结果见 `result.space`，两者都需要可用站位。

- 首尾之间每行 JSON 记录一个场景、对象、角色、排水后的复测结果或加载错误。物件用 `key`、`ordinal`、`id` 对照 SCN，角色用 `actor`。保留重复编号和未激活记录。默认关闭的奖励物件会临时激活检查，其他未激活对象单独标记。
- `stance` 表示在目标附近的可站格中找到了通过距离和交互条件的候选。坐标见 `layer`、`result.x`、`result.y`。`platform` 表示在平台上找到站位。`afterDrain` 记录仙三 M09 排水后再次检查的物件编号。
- `regionSize` 是从候选格反向搜索得到的同层连通区大小。搜索采用点击寻路的障碍、窄道和高度规则。`reachesEntrance` 表示该区域是否包含脚本切场后主角的首个格子落点，空值表示未提取到对应入口。跳跃、传送、换层、开关和 NPC 移动都可能改变可达性。
- `contact` 检查触发矩形与可站格的交集。`no-contact` 需要核对共用脚本的触发区、门槛扩展、脚本驱动和剧情状态。`locked`、`indirect` 分别表示当前未开放和没有走直接交互检查。
- 扫描不会执行完整剧情、结算奖励或验证多个相邻目标的选择优先级。发现问题后从真实入口分别测试点击和交互键，并核对背包数量或目标脚本。修复示例见 `NativeMenuPlayTests.FieldCursor.cs`。

## 验证汇总脚本

在工程根目录运行，无需 Unity 或游戏数据。

```sh
python3 -B -m unittest discover -s Tools/InteractionAudit
```
