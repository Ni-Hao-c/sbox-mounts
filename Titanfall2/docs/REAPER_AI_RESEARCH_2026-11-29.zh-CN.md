# 死神（Reaper）AI：贴身后为何会一直近战

**日期：2026-11-29。结论：这是挂载版近战分支的“拒绝即占位”问题，不是死神没有远程武器，更不等于零售版规定贴身后必须一直砸。** 已静态核查当前工作树和 Steam 安装的挂载 DLL，也核对了零售资源、`D:\northstar` 与零售 `server.dll`；本轮没有运行双死神对打、修改运行时代码或部署。

## 挂载版实际如何选动作

1. **感知 → 交战。** 普通地面 NPC 的目标来自 `Senses.VisibleHostiles`，再做阵营、视线检查及评分。不可见时保留最后已知位置，不用遮挡后目标的实时位置导航。存在有效接触就进入通用 `Titanfall2EngageSchedule`，其中一个长驻任务负责战术选择；它不是逐个运行零售 selector 的解释器。见 [Npc.Tactics.cs:42–89](../Code/Gameplay/Npc/Npc.Tactics.cs#L42) 和 [Npc.Schedules.cs:6–35](../Code/Gameplay/Npc/Npc.Schedules.cs#L6)。
2. **死神落在通用分支。** 两个阵营的 catalog 死神都有内置等离子武器，不是 `MeleeOnly`；默认近战条件是 125 单位内，伤害 55、前摇 0.4 秒、两次近战启动至少间隔 1.6 秒。不挂 Titan Kit，也没有独立的死神战斗调度器。出厂配置见 [GameplayCatalogData.cs:210](../Code/Gameplay/Catalog/GameplayCatalogData.cs#L210) 和 [ActorPrefabLoader.cs:51–89](../Code/Gameplay/Catalog/ActorPrefabLoader.cs#L51)。场景可覆盖这些值。
3. **近战没启动，也挡掉射击和移动。** 目标可见且进入近战距离时，战术 tick 先 `StopMove`，再调 `TryStartMelee`，**不检查返回值**；射击在 `else if`。冷却、已在前摇或控制被占用时，`TryStartMelee` 会返回 `false`，但已经清掉了当前战术目的地，也跳过了射击。每约 0.55 秒运行的移动规划即使找到了退路，也可能在下一次近战范围判断中被取消。真正成功启动近战时，又把普通射击的 `_nextShot` 推迟到同一 1.6 秒；目标持续贴身且其余条件满足时，计时结束后近战会再次先被选中。见 [Npc.Tactics.cs:194–226](../Code/Gameplay/Npc/Npc.Tactics.cs#L194)、[Npc.Tactics.cs:245–267、310–328、446–451](../Code/Gameplay/Npc/Npc.Tactics.cs#L245)、[Npc.Melee.cs:16–27](../Code/Gameplay/Npc/Npc.Melee.cs#L16)。非普通地面交战的备用循环还有类似的无条件 `return`，见 [Npc.cs:314–319](../Code/Gameplay/Npc/Npc.cs#L314)。
4. **有零售配置不等于执行了零售策略。** Catalog 会解析 `BehaviorSelector` 和对应列表；当前普通死神的初始化主要接入侦测距离、视野和武器点射参数。跨越能力响应导航链接；它不等价于在战术选择阶段主动发动零售 `LongJump`。通用危险区躲避也不等价于零售死神的导弹/侧向闪避。见 [NpcAiProfileCatalog.cs:107–120](../Code/Gameplay/Catalog/NpcAiProfileCatalog.cs#L107)、[Npc.AiProfile.cs:23–50](../Code/Gameplay/Npc/Npc.AiProfile.cs#L23)、[Titanfall2NpcNavigationLayer.cs:62–80](../Code/Gameplay/Npc/Titanfall2NpcNavigationLayer.cs#L62)。

Steam 文件 `D:\Game\steams\steamapps\common\sbox\mounts\Titanfall2\package.local.titanfall2.dll`（SHA-256 `B43A5735DDAEA3BCC250CBE2C2699E28377322845444D9DE3A425B51BF7631A3`）反编译结果也包含上述近战范围分支、无条件停步、独占射击分支和共同计时。没有运行中的 s&box MCP 场景可读取本次双方阵营、摆位、NavMesh 或逐 tick 轨迹，因此不能认定用户场景的每一帧都符合该静态推演；该代码已经足以解释报告的现象。

## 零售版与 Northstar 对照

- **原版也可以连续近战，但不是“距离命中条件便吞掉其他决策”。** 零售 SP training VPK 的 `scripts/aibehavior/behavior_super_spectre.txt:23–57` 与 `D:\northstar\mods\Northstar.CustomServers\mod\scripts\aibehavior\behavior_super_spectre.txt:23–57` 的 selector 文本逐行一致（文件字节哈希不同）。`Combat` 中导弹闪避、长跳、侧闪、前闪排在近战之前，之后还有特殊攻击、远程攻击、武器受阻、突进等；`CombatEvasive` 的前几项是导弹闪避、后闪、侧闪、近战，再考虑瞄准闪避、远程及追击等。最小交战距离的通用分支在这里是注释；不要用“原版贴脸必退”替代真实策略。
- **重甲间距是独立规则，不是最小射程。** `D:\northstar\scripts\aisettings\npc_super_spectre.txt` 与零售 SP training、MP common 的同名文件 SHA-256 一致。死神本身在 SP/MP 都是 `ArmorType=heavy`（11–13 行），所以“死神打死神”应覆盖重甲目标路径；`chaseStopDist=150`，`chaseStopDistHeavyArmor=1200`（169–175 行）。这是有条件的**追击停止距离**，不是保证互相后退至 1200，也不意味着重甲不会触发近战。另有 `MeleeChargeEnemyArmorType=normal`（137–139 行）；不要把冲锋近战和普通砸地合并成同一资格。
- **砸地和普通扫击不同。** 原版 AI settings 第 106 行把常见砸地指向 `damagedef_reaper_groundslam`。`D:\northstar\scripts\damage\damagedefs.txt:111–129` 为它定义范围伤害（MP 半径 200，SP 半径 300）、重甲伤害、向上冲量及击退。Northstar `_ai_superspectre.nut:233–244` 是砸地的 FX 回调，不是近战调度或伤害实现；同脚本 326–373 行的 `RequestSpecialRangeAttack` 是投放 Tick 的另一条路径，不能把 `SpecialAttack` 当作砸地。挂载版会播近战动作，但通用命中只用半径 12 的一次短扫掠、伤害参数固定；它没有复现这个独立砸地伤害定义。
- **长跳/闪避有条件。** AI settings 177–195 行提供闪避次数窗口，及长跳检查间隔 8–15 秒、距离 600–1000、配置高度 300。长跳不应作为 125 内原地刷新的退场动作；不能用无条件随机跳来代替。

### 零售原生交叉验证

本机零售根目录 `D:\Game\steams\steamapps\common\Titanfall2\server.dll`，SHA-256 `A5CA3A25C8AE56952A26141B0F6CDCB6C19086C8C39013F7CB345D5D723661AF`。通过本地 IDA 副本只读分析，没有切换用户打开的 `engine.dll` 数据库；该 engine IDB 中未找到本次关键 selector 名称。

| 函数（该构建 VA） | 核实的事实 |
| --- | --- |
| `0x180350380` | 把 `MeleeAttack`、`LongJump`、`MissileDodge`、`StrafeDodge` 等 selector 名绑定到独立函数。 |
| `0x1803236B0` | `COND_CAN_MELEE_ATTACK1` 成立返回 `SCHED_MELEE_ATTACK1`；第二条件还要求额外的冲锋门槛，才返回 `SCHED_MELEE_CHARGE`。两者均不满足返回 0，不占用该候选。条件和 schedule 名称用 `0x18034DB50`、`0x18034F0C0` 注册表核对。零售 `aibehavior/common_schedules.txt:786–814` 也显示普通近战的停步是调度已选中后执行的任务，随后是严格面向和近战执行。 |
| `0x180323470` / `0x18031E760` | 长跳有时间门槛、当前敌人、朝向和距离窗口检查，再走路径/扫掠检查；失败路径可以返回 0。 |
| `0x1803226C0` / `0x18031B830` | 追击消费距离检查，后者针对目标护甲判别选择两个不同的距离字段，再按条件与实际距离比较。不是无条件后撤。 |

证据输出在 `D:\sbox\sbox-mounts\artifacts\reaper-ai-research-20261129`。尚未验证零售关卡脚本在何时切 `CombatEvasive`、全部近战条件的生产逻辑、各条件中断点，也未用原版运行时复现“两只敌对死神”的同场决斗。

## 现有验证缺口

- `artifacts/tf2-npc-melee-20261122/verify.cs` 与 `verified-final.json` 曾用旧 DLL 验证 Reaper 自主近战扣血、命中不耗弹；目标是 `CanFight=false` 的 Stalker，并非另一个会还击的 Reaper。
- [ProjectileGameplay.cs:72–89](../Validation/ProjectileGameplay.cs#L72) 的 Reaper 断言是远程投射物；[NpcTraversalAi.cs:39 起](../Validation/NpcTraversalAi.cs#L39) 的 Reaper 是关闭战斗的导航验证。两者都没有覆盖这里的动作争抢。
- 后续可加独立 `RuntimeValidation` 场景，不覆盖 Steam mount。若复用 `D:\sbox\_codex-build\npc-ai-20261128-runtime`，先检查并隔离指向 Steam 的 `core` junction；bootstrap 可能写 `core/cfg/video.txt`。运行前记录部署 DLL 的哈希，避免拿旧行为的实测来证明当前包。

## 建议修复顺序与复测

1. **先修通用分支，但保留纯近战单位。** 只在 `TryStartMelee` 成功、或已承诺的前摇/恢复仍拥有动作时占用移动；失败就允许其它合格候选继续。装备远程武器的单位把「本次动作不能开火的时间」与「下次近战可启动的时间」分开，否则单改 `else if` 也可能没有实际的开火窗口。Prowler 等纯近战单位仍能追击/接近并在冷却结束时出招，不硬切远程。
2. **再给死神独立选招。** 先接重甲追击间距、退不出去时的射击/侧移、合法闪避和扫描危险，随后接可验证起落点的主动长跳。对照 `Combat` / `CombatEvasive`，让每个候选独立返回「成功占用」或「不适用」，不要把“永不连砸/固定打两下就跳”当作原版逻辑。将砸地作为独立伤害动作，动画触点、范围与击退另行验证。
3. **最小复测矩阵。** 两只相反阵营死神，在可行走平地从近战范围内开始（例如 90～110 单位，避免出生互穿），并从中距离再交战一次；对照一只死神打轻甲、狭窄/无退路地形及 Prowler。记录距离、目标护甲、动作候选与拒绝理由、`MeleePending`/近战与射击计时、移动状态和取消原因、实际 projectile/命中。关键断言：近战拒绝不重复 Stop；有合法退路时移动不会被下一战术 tick 清掉；射击应有合法机会而不是要求近距离必开枪。纯近战仍可连续合法攻击，双方同阵营不应互打。
