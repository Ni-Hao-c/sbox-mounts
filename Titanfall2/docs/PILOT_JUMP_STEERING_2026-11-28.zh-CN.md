# 跳后方向键宽限

## 已核对原版分支

原版存在用户描述的跳后短时间转向，但不是固定0.3秒，也不是持续转鼠标即可反复触发：

- `0x180200200.c` 最终成功出口（第545行）写 `player+11156 = currentTime`。普通地面跳、滑铲跳、superjump 二段跳与内部调用的 wallkick 都会到达；失败请求提前返回，不刷新。
- `0x1801f1bd0.c` 第126–204行在普通空中加速之后检查 `moveData+32 & 0x618`，即新按下的 W/S/A/D 方向位。`0x1802d8b40.c` 第56行将此字段写为 `currentButtons & ~previousButtons`。
- `0x1802d8b40.c` 第101–109行把前向/右向基清除 Z 后各自归一。转向使用当前所有数字方向键组成的世界水平向量。
- `jump_keyboardgraceperiodmin=.2`、`max=.5`、`strength=.7`、`max=.7` 的注册函数分别保存在 movement audit 目录的 `0x180864de0.c`、`0x180864da0.c`、`0x180864d60.c`、`0x180864d20.c`。

因此前0.2秒为0.7混合强度，0.2至0.5秒线性淡出；0.3秒仍有约0.4667混合强度。水平速度方向混合后重新按旧水平速度定长，再把速度改变量限制为冲刺速度的0.7倍；保留垂直速度。高速反向不能瞬间把全部动量翻转。

源码证据位于 `artifacts/pilot-movement-audit-20261127/`、`artifacts/pilot-wallrun-retail-20261127/0x1802d8b40.c` 和 `artifacts/pilot-jump-review-20261128/0x180200200.c`。

## 实现与边界

新增 `PilotMoveMode.JumpSteering.cs` 采集帧和物理步共用方向按键边沿，每次物理步最多消费一次。只在成功起跳时刷新时间，空中基本加速之后应用，不借窗口扩大原本空中加速，不把视角变化或一直按住方向键当成新的方向键请求。

`0x1801FC150` 经后续审计确定为 `window_hint_*` 辅助，旧 movement 报告把它称为 collision/position helper 的表述不够准确。本实现不伪造窗口提示速度修正，也不直接写角色位置；普通碰撞继续由现有 Rigidbody 运动碰撞解决。

新增 `PilotJumpSteeringTests` 验证时间窗口、0.3秒转向、竖直速度保留、按键边沿与纯视角变化、组合方向/忽略俯仰、高速限幅及过期窗口。后续已通过官方 MenuBuild、定向单测和 `--pilot-additional-movement` 原生固定步输入验证；0.1、0.3 秒方向修正有效，0.55 秒仅保留普通空中加速。最终包身份及完整验证范围见 `PILOT_MOVEMENT_COMPLETION_2026-11-28.zh-CN.md`。
