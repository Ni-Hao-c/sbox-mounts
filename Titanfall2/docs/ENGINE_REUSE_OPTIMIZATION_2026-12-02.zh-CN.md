# 引擎能力复用：命中查询与武器屏幕

## 范围

本轮只实施两项局部优化，不改变 host 伤害/护盾规则，不修改铁驭移动、骨骼调度、静态场景后端或粒子着色器。保留工作区原有的未提交改动；未部署到正在运行的 Steam s&box。

### 命中结果复用

[Weapon.cs](<../Code/Gameplay/Weapons/Runtime/Weapon.cs>) 将基础过滤器集中到私有 `CreateBulletTrace`；私有 `TraceBullet` 直接返回 contents 查询结果。[WeaponDamage.cs](<../Code/Gameplay/Weapons/Mechanics/WeaponDamage.cs>) 的 host `ResolveHitscan` 消费这个结果，再执行原有护盾拦截、伤害和效果流程。

保留受保护的 `BulletTrace` builder hook，供引擎兼容调用。当前 Shot 掩码有九个位，两个七标签以内的内容查询加一次普通对象查询仍不可省略；本轮只删除选中 builder 的重复执行。因此 host 每弹丸查询次数由四次变为三次。

### 静态屏幕网格

[WeaponAmmoDisplay.cs](<../Code/Gameplay/Weapons/Ui/WeaponAmmoDisplay.cs>) 保留 authored 顶点、梯形 UV 重建、parent-space 骨骼链和原 PreRender 时机：

- 父渲染变换为均匀缩放时，局部网格只创建一次，之后更新屏幕对象的骨骼局部变换，不逐帧上传顶点。
- 非均匀父缩放仍使用原顶点烘焙路径。单个 TRS 不能表达旋转骨骼与非均匀父缩放组合产生的剪切，不能无条件替换。
- 恢复均匀缩放时仅上传一次原始局部网格。
- 子对象禁用自身插值，但保留父插值；包围盒继续使用原固定 weapon-local bounds 经父插值变换后的结果。在普通帧的 PreRender 阶段读取公开 `GameObject.WorldTransform`；不要读可能等到 `FinishUpdate` 才更新的蒙皮 `SceneObject.Transform`。原生校验曾发现该延迟导致1064单位的误差，已据此纠正坐标来源。
- 不降低 RUI 分辨率，不改变绘制频率或 RUI 程序。

## 未实施：原生拖尾迁移

虽然安装版有 `ParticleSpriteRenderer.VelocityStretch`，但无 ramp 不等于可无损迁移：

1. 原生零长度在最小长度 clamp 前丢弃；PCF 可以在零速/出生帧保留非零最短长度。
2. 原生强制宽度不超过长度，而 PCF 的约束是可选的；dt、随机种子和字段重映射也不同。
3. custom 路径保留 `$texcolorfromalpha`、原版光照与导入高度雾，原生 sprite 着色并不等价。

未确认实际可迁移资产子集，因此没有添加无法证明有用的窄路径，也没有以画面退化换性能。

## 验证记录

- 当前安装提供 `ProjectBuild.exe --project ... --out ...`，而非旧说明中的 `MenuBuild.exe`。已通过官方项目编译；未修改引擎或白名单。
- 相关单元测试启用零售数据后：63 通过，0 失败，0 跳过。见 [最终源码 TRX](<../../artifacts/engine-reuse-20261202/unit/engine-reuse-final.trx>)。
- 原生查询对照：8 场景 × ray/sphere，共16项通过。覆盖普通/导入最近命中、trigger clip、第二标签组、movement-only clip 排除、起点实体内、排除标签和 miss endpoint。见 [最终包查询报告](<../../artifacts/engine-reuse-20261202/trace-results-final.json>)。
- 完整伤害 suite 未全通过：18项结果已记录，随后在 L-STAR flight/ammo cleanup 断言失败。将本轮三个生产文件恢复到变更前版本、保留其余当前源码的隔离副本上，得到相同失败。见 [优化版结果](<../../artifacts/engine-reuse-20261202/weapon-damage-results-fixed.json>)和[基线结果](<../../artifacts/engine-reuse-20261202/weapon-damage-baseline.json>)。未修改 L-STAR 生产逻辑。
- 伤害 fixture 原先仍期待旧客户端 pellet claim 被接受，已改为验证其被拒绝，符合现有 host hitscan 契约；实际开火伤害/弹药断言仍保留。
- 屏幕数值测试覆盖120帧姿态变化、正负缩放、非均匀缩放剪切、模式切换、UV、三角形朝向和父插值包围盒。
- 最终包真实渲染校验通过 R-201、CAR、Hemlok，每枪15个场景：持枪及稳定帧、ADS、换弹、转向、正负均匀缩放、非均匀缩放及恢复。渲染前后检查实际 SceneObject 顶点、UV 和原生包围盒，最大顶点误差约0.000122单位。见 [屏幕报告](<../../artifacts/engine-reuse-20261202/screen-geometry-final.json>)。此检查不等于全部武器的像素级视觉验收。
- 已检查渲染截图。R-201首个捕获帧只有屏幕，额外推进两帧后的[稳态截图](<../../artifacts/engine-reuse-20261202/rspn101-screen-geometry.png>)中模型与屏幕均可见；[首帧证据](<../../artifacts/engine-reuse-20261202/rspn101-first-frame.png>)保留。fixture 仍对首帧执行几何校验，截图取稳定帧；这不宣称解决了完整游戏的首次呈现时序。

## 查询微基准，不是 FPS 基准

同进程交替执行旧 selected-builder replay 与结果复用，各预热10000次，七轮，每轮10000次查询。为避免分层 JIT 切换干扰，记录的一组对照设置了 `DOTNET_TieredCompilation=0`，关闭图形，仅使用合成物理场景。

| 样本 | 旧路径中位数 | 结果复用中位数 | 查询耗时降幅 |
|---|---:|---:|---:|
| 首次固定 JIT 对照 | 42.1199 ms | 36.9180 ms | 约12.4% |
| 最终包对照 | 37.6134 ms | 30.3045 ms | 约19.4% |

均为每10000次查询耗时。存在调度噪声，个别轮次反向；这不能外推为整局 FPS 或真实战斗 CPU 帧时间提升。其他默认 JIT 的原始采样亦保留在产物目录，没有据此选择性宣称游戏性能。

## 假设与风险

- 主路径依赖现有 contents 查询的排序、过滤与同步物理世界语义；没有更改这些规则。
- 屏幕使用现有 unlit、无背面剔除的 RUI shader。非均匀缩放必须保留兼容分支。
- Unverified：整局 FPS、GPU 帧时间、完整多人网络回归及全部武器/Mod 的视觉兼容性。
- 测试与 Validation 目录被仓库现有 ignore 规则排除。本地新增/修改的回归文件已保留，但普通 `git diff` 不会包含它们；本轮没有擅自修改 ignore 或暂存文件。
- 原生验证构建使用现有 `ValidationSuite=--titan-cockpit-rui` 条件排除已知过时的 weapon-optic fixture；实际运行的 suite 由进程参数选择，不等于运行了 cockpit suite。
- 验证期间另一个会话新增的泰坦生命周期 fixture 与已冻结的验证包构造参数不同。本轮仅通过产物目录的 [临时构建排除规则](<../../artifacts/engine-reuse-20261202/native-exclusions.targets>) 排除该未被本轮 suite 引用的文件，没有修改它或其生产代码。
- 原生包围盒会向外量化。几何 fixture 用相同模型及旧父姿态创建不可见参考 SceneObject，对比两边的原生 bounds，而非将未量化浮点 bounds 与原生读回值强行视为相等；顶点和 UV 的原严格误差阈值不变。
