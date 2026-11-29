# 铁御移动状态与第一人称武器／手部动画缺口

后续用户已授权接入。实施结果见 [移动动作、转向与喷气音效接入](PILOT_MOVEMENT_COMPLETION_2026-11-28.zh-CN.md)；下面保留实施前的研究快照。

日期：2026-11-28。用户已确认重点是第一人称武器和手部。本轮核对当前源码、已有原版 MDL 提取文件、Northstar 脚本及近期验证记录；只新增研究记录，没有修改产品代码、构建或部署。

## 结论

基础跑酷多数已有移动逻辑，主要缺口是移动事件、原版动作选择和第一人称动画之间的连接。滑墙已经尝试播放通用单手待机，尚未接完整的单手进入／退出、开火、换弹、跳跃和落地过渡。不能把它描述成完全没有动画，也不能假定原版存在左右各一套独立滑墙片段。

## 当前覆盖

| 状态／动作 | 当前表现 | 未接部分 |
| --- | --- | --- |
| 左／右滑墙 | 通用 `idle_onehanded_seq`，加整副枪模的程序滚转／偏航／位移 | 两侧合并为一个 `oneHanded`；原版单手切换、墙上退镜条件、单手开火和换弹未形成完整状态链 |
| 挂墙 | 共享上述单手路径；程序倾斜幅度较小 | ADS 会禁用 `_oneHanded`，主要回到普通瞄准姿势；缺挂墙进入／退出与持枪动作的明确衔接 |
| 地面起跳／落地 | 空中浮动与落地弹簧偏移 | 原版 `switch_to_jump_iron`、`switch_to_land_iron` 及 crouch 变体未导入／触发 |
| 二段跳／蹬墙跳 | 已有速度、喷气和声音 | 没有专门的第一人称动作事件；本次武器样本未确认独立专用片段，须先查其真实使用通用过渡还是另一个 FPP 动作 |
| 攀爬／翻越 | 自定义位置插值与正弦压枪；没有抓边动作 | 第一人称 traversal 动作、动作阶段与位移的对应关系未接；也未区分不同攀越动作类型 |
| 滑铲 | 已用原版斜握端点、冲刺转滑铲举枪、滑铲后坐及部分姿势化换弹 | 不是完全缺失；素材缺少对应片段时仍有回退；跳入／跳出／落地的完整过渡尚需接入 |
| 冲刺 | 已用原版 `sprint_seq` 与 `sprintraise_seq` | 循环和退出已接，不能列为待从零实现 |
| 蹲伏 | 已有原版位移参数、姿势化拔枪／换弹／ADS | 主要继续补与空中、单手、落地等状态的交叉过渡 |

源码证据（相对 mount 根目录）：

- `Code/Gameplay/Weapons/Runtime/Weapon.cs:270`：墙跑和挂墙合并为单手布尔量。
- `Code/Gameplay/Weapons/Runtime/PilotViewModel.cs:119`：状态入口只有瞄准、冲刺、单手、蹲姿、滑铲；第 137 行在 ADS 时抑制单手待机。
- 同文件第 221 行开始是左右墙的程序姿态；第 233 行开始是攀越压枪；第 239 行开始是空中／落地偏移。
- 同文件第 299 行开火只选 `SlideFire / AdsFire / Fire`；第 321 行换弹姿势只锁定蹲姿／滑铲。
- `Code/Gameplay/Pilot/Parkour/PilotParkourState.cs:4`：表现快照没有普通跳、二段跳、蹬墙跳、落地等一次性事件序号。
- `Code/Gameplay/Shared/Animation/PilotAnimationPlayer.cs:166`：动作集合没有 wall／jump／land／mantle 角色。
- `Code/Resource/Model.PilotView.Stance.cs:35`：已接的蹲姿与滑铲映射。

## 已确认可复用的原版资源

本轮直接只读解析两个既有 MDL 样本：

- `D:\sbox\sbox-mounts\artifacts\tf2-weapon-rig-20261124\ptpov_rspn101.mdl`
- `D:\sbox\sbox-mounts\artifacts\hemlok-ammo-20261128\ptpov_hemlok.mdl`

两者各 97 个序列；不能由此推定所有武器的片段和帧数一致。

| 原版序列 | 已确认语义 | 接入注意 |
| --- | --- | --- |
| `idle_onehanded_seq` | `ACT_VM_ONEHANDED_IDLE`；`ads_blend` 两格各一帧 | 当前已选用的通用单手姿势，不是左右墙专属动作 |
| `switch_to_onehanded` / `_jump` / `_land` | 三个序列共用 `switch_to_onehanded_anim`，16 帧 | 可补不同来源状态切到单手的过渡；不能仅凭后缀当成三个不同动作 |
| `attack_onehanded_seq` | `ACT_VM_ONEHANDED_PRIMARYATTACK`；腰射／ADS 两格 | 补单手开火，必须保留原版两格而非直接套普通后坐 |
| rspn101 `reload_onehanded_seq_02`；Hemlok `reload_onehanded_seq` | `ACT_VM_ONEHANDED_RELOAD`；分别 61／85 帧，30 fps | 按武器查实际序列，不能硬编码统一标签和时长 |
| `reload_empty_onehanded_seq` | `ACT_VM_ONEHANDED_RELOADEMPTY`；rspn101 81 帧，Hemlok 101 帧，30 fps | 换弹中姿势锁定、弹匣事件和恢复时序需一起处理 |
| `ads_out_onehanded_seq_wallrun` | `ACT_VM_ONEHANDED_ADS_OUT`；modifier **要求 wallrun、排除 sliding**；16 帧／30 fps | 是墙跑退镜动作，不是完整墙跑循环；滑铲版本条件相反 |
| `switch_to_jump_iron` / `switch_to_land_iron` 及 crouch 版本 | `ACT_TRANSITION`；`ads_blend` 双格 | 需要一次性跳跃／落地事件与合法过渡条件 |

现有文本旁证：`artifacts/crouch-pose-20261128/retail-poses.txt:23`、`:47` 分别保存 Hemlok 和 CAR 的跳跃／落地 crouch 过渡；`artifacts/p1-p3-retail-probe.txt` 有 rspn101/CAR 单手、冲刺、ADS 序列记录。

两个抽查的武器 POV 只有 `sprintfrac / velocity / ads_blend` pose 参数，没有查到左右墙专用序列或墙侧参数。后续若需恢复原版墙侧差异，应继续核实原生视模逻辑；不能把第三人称 `pt_WallRun_Left_AIM / Right_AIM` 当作第一人称资源。

当前 `pov_pilot_light_ged_m.mdl` 手臂通过 `BoneMergeTarget` 跟随武器 POV 骨架。抽查该手臂 MDL 的 9 个本地序列为座舱相关动作，没有跑酷动作。攀越不能只从这一个手臂模型找：已有原版 `CGameMovement::TraversalMove` 证据表明它会查询独立 FPP traversal activity、读取 `ledgeAngle`，并结合第一人称变换推进位移。证据位于 `artifacts/retail-runtime-research-20261125/movement/0x180208bf0.c:659` 及同目录上层 `movement-findings.md:25`；该旧报告的“当前尚无移动控制器”章节已过时，不适用于本次审计。

## 另外缺失的移动状态

- **滑索 Zipline**：当前 Pilot／地图代码没有对应接线。原版 `D:\northstar\scripts\players\mp\pilot_mp.set:12` 配置速度 600；`D:\northstar\mods\Northstar.CustomServers\mod\scripts\vscripts\pilot\_zipline.gnut:746` 起有上下滑索、循环音和特效生命周期。`client/cl_zipline.gnut` 的同名回调整段被注释，不能拿它当活跃实现。
- **可选 ADS Hover**：当前没有悬浮状态。`pilot_mp.set:43` 默认关闭，`:80` 的 `pas_ads_hover` 才开启；同文件包含原版粒子／声音。它属于可选套件，不能直接加成所有铁御的默认空中瞄准行为。

已有但仍属适配的项目：攀越过程的动作位移与碰撞、挂墙被动套件门槛、滑铲跳的早期 boost 撤回／最大跳速分支、宿主角色碰撞尺寸与落地处理。二段跳公式、宿主重复 coyote 消费、同帧墙跳优先及普通离墙外推已经在后续代码修正，不重复列为缺失。游泳和坐姿交由宿主模式处理。

## 建议实施顺序

1. **先补滑墙／挂墙的单手动作链**：按每把枪的真实序列与 modifier 导入进入、退镜、开火、普通／空仓换弹；避免滑墙与滑铲串用动作。
2. **补跳跃／落地事件和过渡**：区分普通跳、二段跳、蹬墙跳与落地，提供事件序号；先接已找到的原版片段，没有专用素材的分支保留明确回退。
3. **单独恢复攀越 FPP**：确认原版 FPP 模型和动作后，再做抓边／翻越、相机与位移同步以及途中碰撞；不要靠继续调整整枪压低角度代替。
4. **最后补新移动能力**：滑索、可选 Hover；与当前第一人称动画补齐分开验收。

验证时至少覆盖左右墙、进出 ADS、开火、换弹中离墙、空仓换弹、滑铲转跳／落地和换武器。单元或序列名存在检查不能代替原生画面观察；本报告仅说明源码与资源覆盖，没有新增运行时验收结论。

