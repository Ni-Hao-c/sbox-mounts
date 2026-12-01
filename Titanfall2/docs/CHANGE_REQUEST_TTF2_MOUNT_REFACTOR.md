# 变更请求：Titanfall 2 挂载生命周期与缓存安全修复

## 摘要

在临时分支 `ttf2-mount-refactor` 中，修复 Titanfall 2 挂载项目的异步资源生命周期、挂载代际隔离、缓存并发发布和错误可观察性问题。

本请求不包含 `Titanfall2Mount` 全量 catalog 拆分、统一 session worker 管理或静态道具可见性算法重写；这些属于后续架构变更。

## 变更范围

### 异步资源加载

将以下 `async void` 入口改为 `Task`，并保留请求/generation 校验：

- `Code/Gameplay/Weapons/Ui/WeaponScope.cs`
- `Code/Gameplay/Pilot/Ui/PilotCombatHud.cs`
- `Code/Gameplay/Titans/Cockpit/TitanCockpitHud.Artwork.cs`
- `Code/Gameplay/Weapons/Abilities/Tacticals/PilotTactical.ScreenEffects.cs`

`WeaponScope` 和 `PilotCombatHud` 增加组件级 `CancellationTokenSource`：

- 新请求取消旧请求；
- 组件禁用时取消并释放请求；
- `await` 返回后检查取消状态，禁止旧请求提交资源。

### 挂载代际隔离

文件：

- `Code/GameMount.cs`
- `Code/Resource/MaterialPrefetch.cs`

每次 `Mount()` / `Shutdown()` 推进挂载 generation。材质预取任务绑定创建时 generation；旧挂载任务在 remount 或 shutdown 后不再读取新的挂载表。

### 预取错误可观察性

文件：

- `Code/Resource/MaterialPrefetch.cs`

预取异常不再静默吞掉，日志包含材质名称和失败原因。取消异常仍按正常生命周期处理。

### ProcessedCache 并发与诊断

文件：

- `Code/Content/ProcessedCache.cs`

变更包括：

- cache rejection 输出有限次数的诊断日志；
- 按 `(kind, identity)` 串行化缓存发布；
- 写入前验证已发布缓存，已存在且完整的缓存直接复用；
- 增加完整 gzip 流验证入口 `IsValid`。

## 提交

```text
39643fee refactor: make mounted UI loads observable
c10e2b74 fix: reject stale material prefetch work
4d7a8885 fix: expose processed cache rejections
09d06277 fix: serialize processed cache publication
2236208a fix: reuse validated concurrent cache builds
aa1e3288 fix: cancel stale HUD texture loads
```

## 验证

已通过官方 s&box 沙箱编译：

```text
MenuBuild: compiled
exit code: 0
```

本会话中多次对变更执行 `MenuBuild.exe`，最终 UI cancellation、cache deduplication 和 generation isolation 版本均编译通过。

`git diff --check` 已通过，当前临时分支工作区干净。

## 已知限制

1. 当前 checkout 中不存在 `Titanfall2/Tests/Titanfall2.Tests.csproj`，也未发现可用的 `.csproj`、`.sln` 或 `.proj`，因此无法运行仓库指南中的托管测试命令。
2. cache 构建去重发生在 `ProcessedCache.Write()` 发布层面；如果多个调用在进入 `Write()` 前已经完成昂贵解析，解析阶段仍可能重复。完整的共享 `Lazy<Task>` 构建协调器应作为后续变更。
3. 尚未实施全局 session-level worker tracking/cancellation。
4. 尚未拆分 `Titanfall2Mount` 的大型资源表为独立 catalog。
5. 尚未重构静态道具可见性恢复状态机。

## 审查重点

- 检查组件禁用和重新启用时 `CancellationTokenSource` 的生命周期；
- 检查 cache `IsValid` 对损坏 gzip、截断文件和版本不匹配的行为；
- 检查 mount generation 推进时是否覆盖所有后台资源生产者；
- 在具备测试项目和实际游戏内容的环境中运行内容、地图生命周期和资源加载回归测试。

## 建议后续

1. 增加 `Titanfall2MountSession` 和统一 worker tracking；
2. 将 cache 读取结果细分为 `Hit/Missing/Stale/Corrupt/Unavailable`；
3. 把昂贵解析任务提升为共享 `Lazy<Task>`；
4. 在不改变 Validation 反射字段契约的前提下拆分 material/audio/shader/texture catalogs。
