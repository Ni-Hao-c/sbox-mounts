# 铁御移动动作、转向与喷气音效接入

日期：2026-11-28。承接本轮移动表现研究及用户反馈。实现保留 s&box 的玩家／碰撞／网络接口，复用实际 Titanfall 2 模型、动画、Miles 事件与粒子。已按用户后续指示部署到 Steam 安装，未提交或推送。

## 玩家可用行为

- 滑墙／挂墙：原版单手进入、退出、连续 ADS、单手开火、普通和空仓换弹；换弹过程中离墙不会重启装弹，完成后恢复当前持枪姿势。
- 起跳／落地：移动端发布一次性事件序号，武器原版跳／落地动画独立叠加，保留 ADS 动画格；切枪不重播旧事件。二段跳和蹬墙跳在没有独立片段的武器上使用该枪真实起跳过渡。
- 翻越：按高度选原版 `pov_pete_core.mdl` 的 `ptpov_WallMantle_*` 及蹲姿片段，映射到原版手臂；时间由翻越进度驱动。预检查整个路径并逐段扫掠，阻挡时中止，恢复枪械。旁观／第三人称不显示本地大手。
- 滑索：Entities 中的 `entities/traversal/pilot_zipline` 可放置，E 使用，跳跃或蹲下退出；到端点、遇到阻挡或绳索失效退出。原版 `Zipline=1`、端点可解析且没有动态父对象的地图绳索会导入中性描述符，由玩法层接线。纯世界场景不增加玩法。
- Hover：Entities 中的 `entities/items/pilot_hover_kit` 是独立被动拾取物。必须已有 Jump Kit，拾取后在空中 ADS 悬浮；松开 ADS 退出，能量耗尽后落地恢复。随 Jump Kit 重生保留，卸下 Jump Kit 清除，不占 T 战术槽。

## 二段跳之后仍可转向

普通持续空中转向与下面的跳后修正是两个分支。已核对 `0x1801F19A0`、调用点 `0x1801F1D59` 的汇编及原版参数注册：普通多人基线 `airSpeed=60`、`airAcceleration=500`。60 限制的是速度在输入方向上的投影，不是总空速。低于该投影目标时按 500 u/s² 增加输入方向速度；达到目标后仍有 2 u/s² 的微弱转向，必要时缩放三维速度保持原总速。当前实现保留摇杆幅度、该微弱转向分支以及已有高速动量。

因此高速向前时一直按 W 再小幅转鼠标，和松 W 后按 A/D 配合视角转动，转弯效果本来就不同；无方向输入而只转鼠标不会旋转飞行速度。这不能靠统一放大加速度来判定是否更接近原版。角斗场配置另有 85/720，不应拿它覆盖普通多人默认值。当前没有完整接入原版所有状态倍率／自定义 airSpeed、airAcceleration 覆盖；碰撞、积分和特殊状态仍有适配边界。

原版 `0x180200200` 的成功跳跃共同出口记录时间，包括普通跳、superjump 和 wallkick。`0x1801F1BD0` 的键盘转向分支响应起跳后新按下的方向键：

| 距成功跳跃时间 | 额外转向强度 |
| --- | --- |
| 0–0.2 秒 | 0.7 |
| 0.3 秒 | 约 0.4667 |
| 0.5 秒起 | 0，仅剩普通空中加速 |

这不是鼠标自由改写速度，也不会每帧对一直按住的 W 重复施加。方向校正保留竖直速度，水平变化限制为冲刺速度的 0.7 倍。帧输入与物理输入合并消费一次；失败的第三跳或长按跳不会刷新窗口。原版 `window_hint_*` 额外轨迹辅助尚未接入，不把它冒充一般碰撞处理。

## 离墙与运动审计修复

- 挂墙起跳原先共用普通墙跑分支，漏掉“输入幅度不足时按完整视角方向补足”的逻辑，现在按原版补上，包括视角俯仰。普通蹬墙仍保留已有动量，并叠加输入与墙外推力，不把速度强行旋转到准星。
- 朝外输入的 `Dot > 0.7` 条件保留；首个输入采样现在只启动计时，严格超过 0.05 秒才脱墙，修复提前一个采样计时的问题。仅转鼠标而没有方向输入不触发该规则。
- 抓钩拉向台沿时，禁止同时启动攀越、墙跑或滑铲，消除两个 motor 同时改位移／速度的冲突。
- 移动平台上的入滑门槛和 boost 改用支撑相对速度，再加回一次平台速度，避免站在高速平台上蹲下就被误判高速入滑。
- 滑索位移使用真实物理帧时间，不再以 0.05 秒积分上限错误除位移；进度从碰撞解算后的实际位置回算。
- Hover 在落地当帧立即再次起跳时也补回能量，避免宿主 `OnJump` 早于一般落地更新导致漏充值。

## “嘶”与二段跳冲击声

实际读取 `general.mbnk` 后纠正了旧结论：**不能说所有 Jumpjet Start 事件都静音**。

- 普通起跳／离墙使用 `Jumpjet_Jump_Body_*`。
- 二段跳使用 `Jumpjet_Jet_Start_*` 加 `Jumpjet_Jet_Body_*`。
- `Jumpjet_Jet_Start_1P` 共三层，第一层 -96 dB，但还有 Chuff（-13 dB）和 `titanfall_rendered_pops_14`（0 dB、-4.5 半音），两层均保留事件增益 0.7079463。旧实现没有播这个点火事件，漏了主要冲击层。
- 普通 1P 起跳有两层可听主体；二段跳 1P 共六层可听点火／主体。3P 原版数据不同，未人为把 1P 冲击声塞给 3P。
- 喷气事件使用原版层增益，不再额外乘通用的 0.65 混音衰减；其它声音保留原默认。没有添加 EQ、合成低频或替代采样。自由镜头使用 3P 空间声；持续墙跑声随视角切换重新路由。

原事件层导出：`artifacts/pilot-movement-completion-20261128/jumpjet-events.json`。原生音频 fixture 另导出实际已选原素材按 voice 增益／音高混合的参考 WAV；这不是声卡录音，也不代表真人已经听过验收。

## 适配边界

翻越用原片段表现与经过碰撞检查的 s&box 路径，尚未完整重建原引擎动画根轨迹驱动的位置系统。低翻越片段中手臂有时自然位于视野下方，不用固定抬手偏移制造假动作。独立翻越手臂必须放在 scene 根，避免被宿主的第一人称身体隐藏一并打上 `viewer`；组件负责生命周期清理。

Hover 的能量池、响应常数和滑索直线 motor 是显式适配；弯曲绳索、动态父端点、游戏脚本运行时生成的所有绳索不在本轮静态地图自动接线覆盖内。原生专项使用真实 s&box 图形／音频／物理和挂载资产，但场景为合成测试几何；完整地图、双客户端和与零售版逐帧轨迹／听感比较仍需独立验收。

持续空中运动仍有具体差异：普通 `AddVelocity` 将物理步长截断为最多0.05秒，因此物理频率低于20Hz时，加速度和重力积分不足；这与渲染FPS不是同一件事。原版的 movementScale／accelScale、角色配置覆盖和半步重力顺序也尚未完整接齐。本轮没有凭这些差异扩大普通多人60／500基线，逐项证据见 `PILOT_AIR_CONTROL_REVIEW_2026-11-28.zh-CN.md`。

## 验证入口

定向测试：`PilotParkourTests`、`PilotViewModelTests`、`PilotMovement*`、`PilotTraversalTests`、`PilotAdditionalMovementTests`、`PilotJumpSteeringTests`、`PilotJumpAudioTests`。

原生专项：`--pilot-movement-presentation`、`--pilot-traversal-presentation`、`--pilot-additional-movement`、`--pilot-movement-audio`、`--pilot-movement-audit`。回归：`--pilot-jump-detach`、`--pilot-tactical`、`--pilot-tactical-presentation`。

本轮构建和报告统一位于 `artifacts/pilot-movement-completion-20261128/`。最终结果与包身份见该目录 `delivery-manifest.json`。

## 最终候选包与验证结果

包：`artifacts/pilot-movement-completion-20261128/package/package.local.titanfall2.dll`。

- SHA256：`B43A5735DDAEA3BCC250CBE2C2699E28377322845444D9DE3A425B51BF7631A3`
- MVID：`91fe1c0b-b1f7-432a-9fc8-e4dc0ab29b3a`
- 官方 MenuBuild 白名单编译通过；定向单元测试83通过、0失败、0跳过。
- 8组原生专项报告均为 `success: true`，且使用上述同一MVID。用户后续授权后，已部署到 `D:\Game\steams\steamapps\common\sbox\mounts\Titanfall2\package.local.titanfall2.dll`，目标SHA256/MVID均与上述候选包一致；未提交或推送。

| 原生专项 | 结果 | 主要证据 |
| --- | --- | --- |
| movement-presentation | 通过 | Hemlok/CAR原版单手动作、换弹、跳／落地，26张截图 |
| traversal-presentation | 通过 | 原版翻越手臂实际渲染，最大16,853差异像素，碰撞／退出清理 |
| additional-movement | 通过 | Hover拾取和落地重跳，滑索60/30/10Hz，跳后0.1/0.3/0.55秒实际固定步输入 |
| movement-audio | 通过 | 普通／二段跳×1P／3P／自由镜头，实际声层、gain/pitch、路由和自然结束 |
| movement-audit | 通过 | 转视角留墙、严格脱墙计时、抓钩互斥、移动平台滑铲 |
| jump-detach | 通过 | 起跳／连跳／离墙回归 |
| tactical | 通过 | 战术技能行为回归 |
| tactical-presentation | 通过 | 战术声音／屏幕效果回归 |

音频原生fixture须像引擎自带音频测试一样建立Listener，并推动 `MixingThread.UpdateGlobals()` / `MixOneBuffer()`；只推进场景和native panel不足以更新托管播放句柄。补齐测试驱动后六种情况均自然结束，没有给产品加超时强制停音。参考混音WAV全部无PCM削波；1P普通跳2个可听层，二段跳6层，3P对应3层和4层。原始Chuff和Pops也另行导出，见 `pilot-movement-audio/`。

这些结果证明候选包在所列专项内通过，不能代替真实地图、双客户端、零售版逐帧对比或真人听感验收。

部署记录：`artifacts/pilot-movement-completion-20261128/steam-deployment.json`。部署前未发现运行中的s&box；本次更新DLL，核对3个配套运行资产与安装目录一致，保留既有shader。旧DLL与此前 `pilot-jump-fix-20261128/package/` 产物一致。未启动用户游戏或加载地图，下一次启动将从安装目录读取新版。
