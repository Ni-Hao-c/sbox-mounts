# 铁御滑索与独立悬浮套件

## 使用

- 先装备 Jump Kit。Hover 不会自动授予，也不占用或替换 T 战术技能。
- 拾取 `entities/items/pilot_hover_kit` 后，空中按住瞄准触发悬浮。松开瞄准退出，能量耗尽后须落地恢复。随 Jump Kit 记录重生装备；卸下 Jump Kit 清除套件。
- 放置 `entities/traversal/pilot_zipline`，编辑 `Start`、`End` 本地端点，或绑定 `StartAnchor`、`EndAnchor`。靠近并看向绳索按 E 接入，跳跃或蹲下退出，到达端点自动退出。
- 地图桥只接中性 `Titanfall2MapRope` 描述符。由地图导入层确认 `Zipline=1` 和端点，不把装饰绳索或未解析动态父对象猜成滑索。Pure World 不提供这些 gameplay 描述符。

## 原版来源与适配边界

`scripts/players/mp/pilot_mp.set` 提供 `ziplineSpeed=600`；Hover 默认关闭，仅 `pas_ads_hover` 开启。读取 `hoverTightnessVertical=.02`、`hoverTightnessHorizontal=.1`、`hoverMeterRate=1`、`hoverStrafeScale=3`、`hoverSafety=.25`。

Hover 使用 `Boost_Hover_Start/Body/End_1P/3P` 和 `P_team_jet_hover_HLD`。滑索使用 `player_zipline_attach/loop/detach`、`3p_zipline_attach/loop/detach` 和 `P_Zipline_hld_1`，对照 Northstar `_zipline.gnut` 生命周期。

Hover 的归一化能量池、落地恢复、tightness 作为指数响应时间常数、safety 作为入空延迟，是当前 s&box 运动适配，不能称为原版 native 算法已完整还原。未把 `glideDuration` 当成 Hover 时长。资源计时使用完整帧时间，运动响应单独采用限幅步长。

滑索使用直线轨道和 s&box LineRenderer。初始接索经过角色 hull 扫掠，以速度接近悬挂位置；不直接瞬移。沿索运动也做 hull 扫掠，阻挡、失去线段、离索过远、冲突 motor、跳蹲和端点都终止。第三人称挂索动画、绳索弯曲与完整原版双手附件粒子仍不在这一适配的覆盖范围。

## 权限与生命周期

Hover 物品消耗和装备仅由 host 决定，复核所有权、Jump Kit、重复装备、距离和遮挡。独立套件不调用战术槽的 equip 接口。

滑索 host 授予特定线段 session。客户端只能请求结束自己当前 session，重复旧请求不能结束新一次接索；owner 本地记住已退出 session，避免 RPC 延迟造成自动重新附着。地图描述符每秒发现一次，音频和 PCF 对象由各玩家本地表现组件持有并清理。

## 验证

新增 `PilotAdditionalMovementTests` 六组纯规则回归：拾取/ADS/空中/冲突门槛、完整 elapsed 耗能、分步一致性、有限线段交互距离、双端方向选择、端点限位和悬挂偏移。

此文写入时未运行构建、测试或共享原生 runtime；应由主任务统一排期。纯规则测试不能替代 E 交互、真实碰撞、网络 owner/host、死亡重生、音频、粒子和地图端点接线的原生验证。
