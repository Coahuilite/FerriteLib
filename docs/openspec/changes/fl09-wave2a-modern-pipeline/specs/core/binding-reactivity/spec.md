# Spec Delta：自动记账状态与闭合依赖追踪（binding-reactivity）

## ADDED Requirements

### Requirement: FL09-STATE-SIGNAL 轻量自动依赖追踪状态入口
FL SHALL 在 `Public-unstable` 层提供免样板的响应式状态入口，全部构建于既有单线程 `UiReactiveRuntime` 语义之上；不引入后台线程自动派发器、反射或隐式深比较：

1. **`UiStateStore`**：显式所有权的极简入口，封装恰好一个单线程 `UiReactiveRuntime`（`Runtime` 只读暴露；可用既有 Runtime 构造以让多 Host 观察同一状态图）。作者经 `store.State<T>(initial)`、`store.Computed<T>(fn)`、`store.External<T>(readVersion, captureImmutable)` 一行创建状态；内置标量相等策略，零手写通知、零手传 equal。**严禁线程全局单例、严禁隐式首次绑定迁移、严禁静态注册表**。store 释放只解除自身拥有的源；Host Close 仅退订该 Host 自身观察者。
2. **`UiState<T>`**：封装标量或不可变值。`get` 在追踪上下文内自动登记读依赖；`set` 使用明确相等策略（内置值相等 + 可注入 `Func<T,T,bool>` / `IEqualityComparer<T>`），值未变不标脏；值变化立即更新存储并仅标脏依赖它的观测者／UI 节点。不要求消费者手写字符串键 `NotifyChanged`。
3. **`UiComputed<T>`**：**只读**懒求值纯派生状态，自动追踪实际读取到的 `UiState` / `UiComputed` / `UiReactiveSource` / `UiExternalSnapshot`；上游未变不重算；遵循 R1 纯失败依赖缓存语义与 FL08-U6 纯读取禁写红线。
4. **`UiExternalSnapshot<T>`**：**只读**极薄桥接，供无法改写源码的既有模型或第三方 Mod。作者声明 `(Func<long> readVersion, Func<T> captureImmutable)`、可选 `(Func<object?> sourceIdentity)`（默认 null 即仅版本探测）与显式相等；构造即执行首次探测——PATCH1：首次与后续探测走**完全相同的纯失败通道**，无哨值、无吞错基线。仅在版本号前进（或 source 身份 `ReferenceEquals` 不等）或显式 `Invalidate()` 时重读；重读值经相等比较，值未变不标脏；探测/capture 异常进入纯失败通道（保留最后成功值 + 记录 `UiReactiveFault`）——**「清故障」或判「未变」只允许出现在成功读取路径**，绝不伪造未变、绝不清除既有故障、绝不触碰保留值；不得以无界深比较替代版本令牌。宿主在**任何跳过同步判定之前**独立鲜核全部已注册外部源的廉价版本（闭合域常核；track-only 页注册过快照时同样核）。

5. **`UiBindings` 工厂方法**：`State<T>(key, initial)`、`Computed<T>(key, fn)`、`Snapshot<T>(key, readVersion, capture, equal?, sourceIdentity?)` 直接在所属 `UiBindings` 的 Runtime 上创建状态并完成 `Tracked` 登记；绑定键自动纳入脏依赖追踪，消费者无需重复手写 `NotifyChanged`。
6. **RimWorld 存档辅助（Adapter 层）**：RimWorld 适配器 SHALL 提供 `VerseUiScribe.Look` 一行式 `Scribe` 读写桥（明确标量类型：`int`、`float`、`bool`、`string`、枚举；无泛型反射）。`Scribe.mode == Saving` 只读写出当前值；`LoadingVars` 读入完成后在 owner（该 state 自身的 Runtime）上发布新值。`Scribe` 依赖不得进入中立核心，不得改变任何既有消费者持久化。

`UiBindings` SHALL 支持直接绑定 `UiState<T>`、`UiComputed<T>`、`UiExternalSnapshot<T>`（含只读与可写），含只读端点的展示消费与可写端点的业务提交。

#### Scenario: 一行状态驱动闭合同步域
- **GIVEN** 页面全部 value/option 绑定经 `BindTracked` 族或 `UiBindings` 状态工厂登记，无任何普通 getter
- **WHEN** `UiState.Value` 被写入不同值
- **THEN** 仅依赖该状态的观测者与 UI 节点标脏，Host 的展示需求修订前进
- **AND** 未依赖该状态的节点不被重测、不重绘

#### Scenario: 外部快照版本未变不重读
- **WHEN** 宿主在跳过同步前鲜核 `UiExternalSnapshot` 的 `readVersion`，版本与上次捕获一致且 source 身份相等
- **THEN** 不重读 `captureImmutable`，不标脏
- **AND** 版本探测抛出异常时该源进入纯失败通道，其余复用判定照常，绝无「伪造未变」

## MODIFIED Requirements

### Requirement: FL08-ORDINARY 普通读取保持原采用条件（Step 2A 过渡边界声明）
（原文条款完整保留，追加边界标定：）

- Step 2A 期间既有普通 `BindValue` / `NotifyChanged` 与 FL09-REGION-SOURCE 仍是合法过渡路径，供 US 现有页面与既有门禁平滑衔接；其「普通展示读取在 Repaint 执行、普通布局输入在同步点执行」的采用条件在**未闭合域**逐字保留，包含「Repaint 总是先同步再绘制，玩家看到的像素与逐 pass 执行等价」。
- **闭合现代域**（全部活跃 value/option 输入均由 `Tracked` 登记覆盖，即无未闭合的裸普通 getter 洞）SHALL 不再依赖「每 pass 盲目轮询未通知普通 getter」：任何未宣告变化且未通过 `UiState` / `UiExternalSnapshot` / 显式通知进入脏域的后台静默改动，在帧内与跨帧的 `Repaint` 不再保证被重复拉取。
- **PATCH1（P0-1 双域门）**：普通 getter 页在 Host 启用 `ModernTrack`（`ExperimentalModernPipeline`，仍含普通 getter）时，其「Repaint 总是先同步再绘制」收窄为「每帧首个同步 pass 先同步再绘制，同帧后续 Repaint 直接复用本帧同步结果」——普通静默改动仍按帧被采纳（采纳时钟由「每 Repaint」变为「每帧首 pass」），但不再要求同帧 Repaint 重同步。未启用任何 track 的既有页面逐字保留「Repaint 总是先同步再绘制」原合同；既有 3,932+ 断言页面因不启用 opt-in 而不受影响。
- 域闭合判定本身不改变任何未采用现代路径页面的既有行为。
