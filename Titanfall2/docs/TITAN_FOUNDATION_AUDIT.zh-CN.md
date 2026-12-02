# 泰坦数据底座：架构审计与迁移规划

**决策建议：先做可解释的只读解析，再逐条切换执行路径。** 全部机体从第一阶段就应出现在审计清单里；不必从第一阶段就共用一个执行器。成功的标准是：给出某次动作，开发者可以追出「谁在用什么装配、为什么选这个片段、主机何时允许提交、实际接触了什么、哪些仍是移植假设」。

**范围与基线。** 基于工作树（HEAD `bf4d3b75`，含既有本地修改）的静态架构审计，覆盖默认机体目录、主要运行子系统、代表性实现和验证入口；不是对每个动作、每个挂载资产的逐帧认证。未改游戏代码，未运行游戏或测试。以下行号均指此次工作树；本地原版脚本用于对照，不代表运行中一定选中了该来源。

## 1. “全部泰坦”的计数单位

[默认机体目录](<../Code/Gameplay/Catalog/GameplayCatalogData.cs#L229-L242>)定义 **8 个可驾驶身份、7 种非空能力套件、4 个 FD 专用身份**。阵营副本不是新机体；模型也不是套件键。下表是默认目录，不是对用户覆盖后的断言。

| 默认身份 | 默认主武器／角色差异 | 迁移验收样本 |
|---|---|---|
| Ion | particle_accelerator | 普通拳接触；激光与共享能量不重复消费 |
| Tone | sticky_40mm | 目标锁与 Salvo 弹药缺失时的拒绝策略 |
| Scorch | meteor | 热盾持续拦截、火焰波，不把持续效果变成一次伤害 |
| Legion | predator_cannon | 模式切换与 Smart Core，主武器状态不能被普通技能重置 |
| Northstar | sniper | Flight Core 投射物有后备定义；缺失策略不能照搬 Tone |
| Ronin | leadwall | 普通剑击、剑核心、Arc Wave 必须区分动作与提交条件 |
| Monarch | xo16_vanguard | Rearm 与分层升级，装配变化不能污染基础定义 |
| BT-7274 | xo16_shorty，复用 Monarch 套件 | 模型、语音、武器、基础属性保持独立，不因共享套件被覆盖 |
| Arc / Nuke / Elite Monarch / Mortar | 分别是电弧、核爆冲锋、精英君主、迫击炮角色 | 共用底盘模型不意味着可驾驶；保留 FD 武器特例和行为控制，不挂 Seat/玩家 Core |

依据：[FD 装配](<../Code/Gameplay/Catalog/ActorPrefabLoader.cs#L127-L148>)、[FD 构建边界](<../Code/Gameplay/Catalog/ActorPrefabLoader.cs#L185-L195>)、[核心差异](<../Code/Gameplay/Weapons/Abilities/Cores/TitanCore.cs#L174-L231>)、[升级分支](<../Code/Gameplay/Weapons/Abilities/Kits/TitanPassiveKit.cs#L13-L34>)。建议按 **actor ID → 套件、角色、装配引用** 表达身份，不新增一个包罗万象的 `TitanType`。控制者（驾驶员、Auto-Titan、敌方 AI）是运行上下文，不是机体型号。

## 2. 子系统审计：保留什么、缺什么

| 域 | 工作树中的证据 | 处置 |
|---|---|---|
| 注册、装配、覆盖 | [目录条目整条替换](<../Code/Gameplay/Catalog/GameplayCatalogData.cs#L245-L279>)；[快照 JSON 命中后不再叠本地 JSON](<../Code/Gameplay/Catalog/RetailScriptReader.cs#L34-L52>)；[机体配置另用字段合并](<../Code/Gameplay/Weapons/Abilities/Kits/TitanChassisProfile.cs#L245-L284>) | P0：分别记录目录替换、机体补丁、武器 Mod 的语义；不要为追求统一改变旧包行为。 |
| 内容快照、规则读取 | [现有会话缓存及重置](<../Code/Gameplay/Catalog/GameplayDataCache.cs#L24-L69>)；[AI 快照来源身份](<../Code/Gameplay/Catalog/NpcAiProfileCatalog.cs#L216-L219>)；[模式块和显式 Mods](<../Code/Formats/Scripts/NpcAiKeyValues.cs#L79-L88>) | 复用快照与来源身份；对选中的关键字段增加来源链。不要维护第二份全局静态真值，也不要把实际胜出的 Mod 记成原版。 |
| 主武器、弹药与技能装备 | [武器的 MP/Mods 读取顺序](<../Code/Gameplay/Weapons/Data/WeaponData.cs#L17-L30>)、[#base 解析](<../Code/Gameplay/Weapons/Data/WeaponData.cs#L230-L254>)、[默认武器目录](<../Code/Gameplay/Catalog/GameplayCatalogData.cs#L130-L139>) | 不重写解析器；区分“当前主武器读取固定 MP”和“其他读取器有 SP/MP 能力”。让装备选择引用武器定义，不复制火控和装填状态。 |
| 玩家动作、AI、网络 | [AI 已同步动作序号与阶段](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.Ai.cs#L7-L13>)；[事件提交和明确标注的时序回退](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.Ai.cs#L343-L374>)；[Rearm 起点与复查](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.Rearm.cs#L20-L55>) | 复用“主机一次开始、一次提交、可取消”的契约。玩家输入与 AI 选目标保留各自入口；不能让已准备完的 AI 再走第二次前摇。 |
| 近战、动画、反馈 | [主机按固定时间扫掠](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.cs#L420-L473>)；[起手音效 RPC 兼管动画](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.cs#L613-L626>)；[驾驶舱自行选片段](<../Code/Gameplay/Weapons/Runtime/TitanCockpitView.Offhand.cs#L283-L297>) | 首条迁移链。模型事件能否定义接触帧尚未验证。将动作开始、可命中窗口、实际命中拆开；不让渲染帧决定伤害。 |
| 核心、防御、被动 | [各核心激活与提交](<../Code/Gameplay/Weapons/Abilities/Cores/TitanCore.cs#L174-L231>)；[护盾与墙比较最近拦截点](<../Code/Gameplay/Weapons/Abilities/Defense/TitanDefense.cs#L70-L119>)；[被动与君主升级](<../Code/Gameplay/Weapons/Abilities/Kits/TitanPassiveKit.cs#L2-L34>) | 参数、资源、资格可解析；护盾拦截、捕获、弹道、持续生效或升级由专用执行器负责。共享接口不等于共用公式。 |
| 驾驶、运动、生命 | [运动配置映射及姿态规则](<../Code/Gameplay/Titans/Chassis/TitanLocomotionRules.cs#L7-L40>)、[Doomed 常量](<../Code/Gameplay/Titans/Chassis/TitanLifeState.cs#L9-L13>)、[驾驶员接管／释放](<../Code/Gameplay/Titans/Chassis/TitanSeat.Session.cs#L10-L38>) | 区分原版设置、移植比例与游戏规则。可追溯化基础参数；碰撞、驾驶员交接与生命状态留在现有运行层。不要把角色当前血量写回共享定义。 |
| 登机、骑乘、电池、处决 | [互动片段时长](<../Code/Gameplay/Titans/Interaction/TitanInteractionPresentation.cs#L68-L75>)、[电池与骑乘规则](<../Code/Gameplay/Titans/Rodeo/TitanRodeoRules.cs#L6-L10>)、[处决按角色片段和后备值定总长](<../Code/Gameplay/Titans/Chassis/TitanTermination.cs#L189-L198>)，但[击杀检查使用固定比例](<../Code/Gameplay/Titans/Chassis/TitanTermination.cs#L219-L230>) | 第二批证据审计。片段时长已知不等于击杀帧已知。双参与者同步与释放不应塞进单人技能执行器。 |
| 驾驶舱、HUD、音画 | [Rearm 驾驶舱消费权威经过时间](<../Code/Gameplay/Weapons/Runtime/TitanCockpitView.Rearm.cs#L10-L24>)；[普通拳冲击来自主机结果](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.cs#L559-L565>) | 视角各自解析动作和资源，消费同一动作身份／结果；UI 展示权威资源状态，不拥有消费逻辑。不要求所有姿态都复制整个动画序列。 |

## 3. 优先解决的三个证据问题

1. **补丁能改掉用户没有填写的值（已修复）。** 原先 [机体覆盖合并](<../Code/Gameplay/Weapons/Abilities/Kits/TitanChassisProfile.cs#L260-L303>) 从 `overlay with` 起步，`HoldDefense` 用逻辑或，无法显式从 true 改为 false；未回填的 `CoreName` 会沿用 DTO 默认名。现已改为可空字段的 `ChassisPatch.ApplyTo(baseline)`，以 `baseline with` 回填。
2. **有些字段可直接读取，有些不能。** 参考拳击定义（`scripts/weapons/melee_titan_punch.txt`）给出 SP/MP 距离、角度、伤害、动作标识和特效表；参考脚本（`scripts/vscripts/melee/sh_melee_titan.gnut`）询问原生攻击是否激活，并找锥体内可见目标。当前球形扫掠、前摇不是仅换一张配置表即可变成原版判定。不要把总动作时长、挥拳声音事件或任意发射事件当作命中帧。
3. **数据化不能替代算法修复。** [现有扫掠](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.cs#L482-L510>)在识别阻挡墙前将其加入已命中集合，后续轮次可能跳过同一墙；[墙面接触和敌人命中共用标记](<../Code/Gameplay/Weapons/Abilities/Kits/TitanKit.cs#L559-L565>)。将这两项作为独立行为修复，和“等价迁移”分别提交、验证，避免修复被当成配置误差或反过来。

## 4. 最小设计与数据流（建议，未实现）

1. **解析定义。** 输入是当前内容快照、机体身份、游戏模式和本次明确选定的装备／Mods；输出是不可变的有效定义。配置优先级按现有格式和入口解析，而不是强行规定一套“后写总是赢”。常规运行只读解析值；诊断能按需输出 `字段 → 最终值及单位 → 来源文件/块/键 → 来源身份 → 覆盖前值 → 选用原因`。同名文件不同来源、不同内容快照不得误复用。
2. **按证据分类。** ①直接读取的资源字段；②从模型事件或片段推导（列出事件及算法）；③移植规则或实测还原（列测试条件）；④未知/缺失。另列实际内容提供者：原版、Mod、用户覆盖不能和证据强弱混为一列。缺失时沿用或拒绝必须由各域明确声明；不静默补零，不统一改成拒绝。
3. **运行一次动作。** 首次只在普通拳落地：主机确定动作序号、变体和起点；在有效窗口由碰撞执行器产出接触结果。客户端依据主机时钟和序号采样本地视角；收到晚到、重复或已取消的消息不再重播旧动作。持久状态需要可恢复的同步信息，瞬时音画用事件；不按物理帧广播骨骼。不在这一步迁所有技能。
4. **扩展的判断标准。** 第二个有相同需求的动作先比较差异；第三处确有共同语义时再抽公共实现。已有 Rearm、Arc Wave 做对照即可，不要求先改它们。共享定义不意味着所有场景共享同一个网络组件、冷却或状态机。

## 5. 分期实施与放行门槛

| 顺序与产物 | 放行条件 | 限界／可退回点 |
|---|---|---|
| **A. 全目录只读清单 + 字段溯源样例** | 输出全部默认身份、套件/FD 角色、主武器、可驾驶性、模式及来源；Ion 普通拳完整展示已知与未知字段；BT 与 Monarch 不混淆；Mod 获胜不标成原版。 | 不改变战斗。先验证样例输出是否回答设计问题，再确定公共类型。 |
| **B. 解析与兼容契约测试** | 覆盖继承、模式、显式 Mod、目录整条替换、缺席/false/0、快照切换；用旧值与新值并排比对。故意修正的差异逐条签认。 | 不双写，不执行两次动作；保留旧读取路径至对应域通过。 |
| **C. 一次普通拳贯通** | 驾驶员／旁观者、连续两拳、挥空／墙／墙后敌人／直接命中、提交前退出或死亡、重复消息；记录主机提交、动画姿态、冲击帧。掌握证据前不改打断顺序和手感。 | 等价接线与碰撞 bug 分开；如果找不到可信时标，显式保留兼容值和诊断，不宣称还原。 |
| **D. 跨机体验证，再迁移** | Ronin 剑与 Arc Wave 验证变体和模型事件；Monarch Rearm 验证换驾驶员取消和 AI 不二次前摇；Ion 盾、Tone/Northstar 核心证明持续型与缺失策略可保留。 | 先验证共性，再迁资源、时序、反馈；不先抽通用效果引擎。 |
| **E. 按域收尾** | 生命／运动参数、登机／骑乘／处决、四种 FD 逐域补来源与生命周期用例。迁完一域删一份重复真值；未证实的字段保留缺口说明。 | 保留公开组件名、预制体路径与测试反射契约。铁驭移动不在本计划内。 |

**验证顺序：** 解析器单测 → 同一内容快照的新旧结果对照 → 官方沙盒编译 → 原生运行验证 → 主机/远端双视角录制。现成的[AI 时序断言](<../Validation/TitanAiAdvanced.cs#L65-L85>)可复用其方法：提交前不得扣能或伤敌、同一序号只提交一次。不能套用别的技能的容差来证明拳击已经对齐。

**未验证（Unverified）：** 当前用户实际加载的 Mod/覆盖、各拳击模型的接触事件、原生有效窗口及逐帧视觉偏差、远端延迟行为、全部机体运行时是否通过已有测试。全目录静态覆盖不等于所有资源字段已逐项审核。下一次实施应从 A 的真实挂载快照报告开始，不应从手填全技能参数表开始。
