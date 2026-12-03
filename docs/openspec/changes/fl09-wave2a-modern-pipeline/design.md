# FL09 Wave 2A：现代执行的门控和输入边界

设计基于 0.9.x 的 `83e8b7a`。D0–D8 说明每项能力何时启用、哪些值可复用，以及保留旧路径的条件。

## D0 两个独立的启用条件

编辑代理、固定原生槽、视口绘制剔除与文本审计不要求全部读点闭合。UiHost.DrawFrame 每个 pass 分别决定 ModernTrack 与 ModernClosedDomain：

- **`session.ModernTrack`** = `ExperimentalModernPipeline`（UiHost 显式 opt-in，默认 false）∧ `manifest.TieredEvents` ∧ 后端展示隔离可用（`IUiIsolatedPaint.CanIsolatePaint`）∧ 执行声明固定原生槽（`IUiFixedNativeSlots`，帧首守卫分配成功）。**不要求 presentation，不要求 `!HasOrdinaryReads`**。门控六项与 getter 闭合无关的能力：
  1. 同帧 `Layout → Repaint` 复用（绕开 `!repaint`；普通页每帧首个 pass 仍是同步点，普通 getter 静默改动按帧采纳——采纳时钟由「每 Repaint」变为「每帧首 pass」）；
  2. 单一激活原生编辑代理 + **`UiControls.Edit<T>` 自身在 ModernTrack 下直接绘制纯 FL 外壳**（真编辑器样式 insets + 隔离出口）——US `UsSparseFieldWidget` 等 `ctx.Controls.Edit(...)` 调用零样板即得 0 静置 / 1 激活；
  3. `O(1)` 固定原生 ID 足迹（帧首守卫 + 帧尾补槽，恒定 2，见 D3）；
  4. 可靠边界滚动视口 Paint 剔除（D6）与组合输入滚动钳制（D4）；
  5. 键控 `UiFitAudit`（D7 编译条目作用域）；
  6. **显式保留区域**（`UiLayoutEngine.Regions.DrawRegionCore`）在 `StaticPointerPass` 上跳过冗余 `Operate`（区域合同本身即「未宣告变化不重跑」，与 getter 闭合正交；非区域普通控件 funnel 的静止跳过仍留在闭合域，守住 FreshRepaint 逐控件采纳合同）。**PATCH2 悬停限定**：真实 RimWorld 窗口不开 `wantsMouseMove`，悬停/移出只表现为普通 `Layout`/`Repaint` pass——跳过条件收紧为「当前未悬停 **且** 上一 pass 也未悬停」（`RegionLeaf.PointerOver` 记录），悬停中的一与刚移出的一照常 `Operate`，其余 ~98% 仍跳过；`ButtonWidget` 悬停高亮、移出清理与消费者整行帮助/热切语言刷新全部保住。
- **`session.ModernClosedDomain`** = `ModernTrack` ∧ presentation 已接入 ∧ `bindingOwner.HasClosedModernDomain`（`reactiveEnabled && !HasOrdinaryReads`）。仅门控：**跨帧**跳过 `Layout` 同步（`finally` 的 Repaint 收口让位）、`UiControls.Interactions.PointerInteraction` 普通控件静止跳过、闭合域常开 `ProbeExternalSources` 轮。
- **PATCH3 激活边界（设计错误修复，见 LESSONS「A session gate that the draw entry point resets is not a gate」）**：两扇门不再经共享公共入口存活——`UiHost` 拆出 `private void DrawCore(viewport, snapshot, modernTrack, modernClosed, modernGuard)`：入口写入会话门、**finally 无条件归零**（不向下一帧/手工调用泄漏）。`public void Draw`（手工分相兼容道）恒传 `(false, false, null)`；`DrawFrame` 主绘制传本帧判定三元组；`UiReactiveFault` 恢复道传 `(false, false, null)`（恢复只画带/标记，非现代轨）。此前 `7284757..a45c3fb` 的 `DrawFrame→Draw` 复用使全部绘制道消费者在 `engine.Draw` 内恒见 `ModernTrack==false`（现代能力实际零执行覆盖），PATCH3 起才真实激活。
- 两门皆不成立（含全部既有测试页面——`ExperimentalModernPipeline` 零既有设置点）→ 逐位保留 83e8b7a。既有 3,932+ 调度计数断言不受影响；US Phase 2 仅需 `host.ExperimentalModernPipeline = true` 即吃满 track 收益，Step 2B 再逐页 Tracked 化升级到闭合域。
- 下拉闭态摘要（D5）自始为**字段级**判定（descriptor Tracked 且 presentation 有缓存才走摘要，否则回退全读），不依赖任何域门——US 逐 selector 迁移即得。

## D1 同步边界（裁决 4 + PATCH1；`UiHost.cs` / `UiLayoutEngine.Pipeline.cs`）

- `UiHost.DrawFrame:455` 的 reuse 合取式：`!repaint` → `(modernTrack || !repaint)`；`finally:512` 的 Repaint 收口仅当 `!modernClosed`。兼容（未 opt-in）域逐位保留 `!repaint` + Repaint 收口。
- 跳过同步之前（reuse 判定求值前）：闭合域常跑 `bindingOwner.ProbeExternalSources()`；track-only 页在**注册过外部快照**时同样运行（`HasExternalSnapshots`），保证同帧 Repaint 复用也绝不伪造「未变」。探测 = 独立鲜读廉价版本（含 source 身份 ReferenceEquals，不得仅凭数值 `>`），失败入该源纯失败通道（R1），成功路径才允许清 fault。
- `CanReuseSynchronization`（Pipeline:151）复用判定含 committedRevisions/dirty/tripped/scroll-target/环境修订全查；跨帧复用无需新增条件。
- 文字几何复用的诚实边界：`CaptureEnvironment == null`（1.7 实时后端）时仅按可观测集合复用；无伪令牌。
- 完整保留：兼容域周期收口、`toolOperationAttempted` 二次同步、`DisplayRequired`、scroll clamp/待滚目标、`UiRegionSourceFailure`/`UiReactiveFault` 隔离、`EndFrame`、手工分阶段 `Draw`（PATCH1 后手动入口同时清 `ModernTrack/ModernGuard`）。

## D2 状态入口（裁决 6；`Kernel/Neutral/UiStateSignals.cs`）

- `UiStateStore` 封装恰好一个单线程 `UiReactiveRuntime`；`State/Computed/External` 工厂零手传 equal（内置 int/float/double/bool/string-ordinal/枚举标量策略，其它类型要求显式 comparer）；**严禁线程全局单例/隐式迁移/静态注册表**；显式传入 Runtime 即多 Host 共享同一状态图；Host Close 只退订自身观察者。
- `UiState<T>`：内部 `UiReactiveValue<T>`；set 相等即静默，`NotifyChanged()` 显式重发。
- `UiComputed<T>`：`UiReactiveComputed<T>` 只读包装（R1 纯失败、FL08-U6 禁写）。
- `UiExternalSnapshot<T>`（PATCH1 item 4 修订）：只读；`(Func<long> readVersion, Func<T> captureImmutable)` + 可选 `Func<object?> sourceIdentity`；构造即经 `Probe()` 走同一纯失败通道（**PATCH1：删除 `SafeVersion` 哨值吞错**——失败置 `UiReactiveFault`、`probed=false`，绝不被后续探测误判「版本未变」）；`Probe` 版本相等且 source 身份 `ReferenceEquals` 相等才短路；`fault=null` 只允许出现在成功读取路径；值未变不标脏；无界深比较禁令保持。`UiBindings.Snapshot(...)` 工厂透传 `sourceIdentity`。
- `UiBindings` 工厂 `State/Computed/Snapshot/Store` 全部落 `BindTracked` 族；新增 `internal HasExternalSnapshots`（PATCH1）。
- `VerseUiScribe.Look`：显式 int/float/bool/string/枚举五重载、零反射；Saving 只读写出；LoadingVars 读入后经 `state.Value` 在 owner 自身 Runtime 发布；harness `VerseStub` 已补 `Scribe/LoadSaveMode/Scribe_Values` 惰性声明。

## D3 O(1) 固定原生足迹 + 事件驱动指针轨（裁决 5 + PATCH1 item 2；`VerseUiExecution.cs` / `UiControls*.cs` / `UiLayoutEngine*.cs`）

- **恒定四连拍 2/2/2/2（PATCH1：废除帧初预判）**：`IUiFixedNativeSlots` 重定为三段——
  1. **帧首** `ReserveCaptureGuardSlot()`（`UiHost.DrawFrame` 于派发前调用）：分配 1 个 passive `GetControlID` 守卫槽并清零 `editorCalledThisPass`；
  2. **调用点** `NoteNativeEditorDrawn()`：`EditCore` 真正执行 `Verse.Widgets.TextField/TextArea` 时置位（原生调用自身消费 1 个顺序 ID）；
  3. **帧尾** `CompleteFixedPassSlots()`（`UiHost.DrawFrame` 绘制走完、`EndFrame` 之前；弹窗与后效之后）：`if (!editorCalledThisPass) PrepareControl(FixedEditorIdle)` 补 1 个 passive 占位。
  空闲 = 守卫1+补位1 = **2**；首次 MouseDown 激活 = 守卫1+原生1（跳过补位）= **2**；聚焦持续 = **2**；失焦 = **2**。不依赖 1.7 未验证的 `GUI.TextField(id,…)` 重载；绝不双计、绝不缺计。
- `UiControls.GetControlId` 在 `ModernTrack` 下返回会话缓存守卫键（帧首已分配，无逐控件 ID）；兼容域逐控件 `PrepareControl` 逐字保留（S6/1.6 混排证明失败 → 永不 opt-in）。守卫与原生编辑 `hotControl` 互不覆盖（守卫只在真实 FL capture 期写 `hotControl`；编辑走命名焦点）。
- `DrawRegionCore.Operate` 静止跳过改吃 `ModernTrack && StaticPointerPass`（PATCH1：区域合同与 getter 闭合正交，US 行为页真实生效）；普通控件 funnel 的静止跳过保持 `ModernClosedDomain`。
- 帮助轨：引擎「先 `IsMouseOver` 命中再 `PublishHelp`」保持；hover 旧/新目标与离开清理由既有 `PublishHelp`/grace 机制维持（静止 pass 不发布新 claim；语言/绑定/几何修订变化即同步点，帮助随下一合法 pass 刷新）。

## D4 单一激活原生编辑代理（裁决 1/2/3 + PATCH1 items 3/6/8；`UiControls.Editing.cs` / `TextFieldWidget` 等）

- 身份：`fl-edit/<session>/<node>/<scope>`（禁全页共名、禁按点击新名）；会话单激活登记沿用 `ActiveEditState`。
- **PATCH2 公开外壳入口**：`UiEditShell.PaintInactive(rect, ctx, shown, multiline)`（Public-unstable 静态助手，内部转调 funnel 的 `PaintPassiveShell`）——消费者把未激活框静置外观迁入自己的纯 `Paint` 道（区域合同）时与 FL 外壳**同一实现、同一像素**，杜绝 Paint 自拼 spacing 对 Operate `EditorTextInner` 的 2–3px 水平跳动；`IUiEditorTextInsets.HasEditorInsets(multiline)` 按请求样式实查（多行样式独缺时判无能力→回落 spacing 并记样式回退诊断，PATCH2 item 3）。
- **ModernTrack 全域生效（PATCH1 item 1.2）**：`Edit<T>` 在未激活、无结算请求、无有效首击时**直接早入纯绘制外壳**——外壳绘制内聚在 funnel 自身（`PaintPassiveShell`），故任何经 `Controls.Edit` 的输入框（含 US 稀疏框与直接调用者）零样板获得 0/1 足迹；FL 三控件不再各自重复绘壳（避免双绘）。外壳 = Surface 背景/边框 + Editor purpose 有效 run + **真实编辑器样式内缩**（`IUiEditorTextInsets`：`CurTextField/CurTextAreaStyle.padding + contentOffset`，水平与竖直；无能力时回落 `Geometry.Spacing` 并记一条样式回退诊断）+ 文本经 `IsolatePaint` 隔离出口（RW 1.7 → `backend.DrawText`，绝不走消费 pending name 的 label 路径）；激活分支（含原生 `Edit`）绝不包裹隔离。
- 首次 `MouseDown` 交接（PATCH1 item 3）：kernel 预检「可靠排列、主键、未消费、有效 clip、层级、外部 `hotControl`」，**绝不提前 `Use()`、不抢 FL capture**；`UiNativeEdit` 新增 internal `PointerActivation`（公开 Stable 构造与表面零改动），指针激活首击时置位——适配器 `EditCore` 对 pointer 激活**只 `SetNextControlName` + 原生 `TextField/TextArea`，不预调 `GUI.FocusControl`**（让原生 `TextFieldImpl` 依原始 MouseDown 自设 `keyboardControl/hotControl/TextIndexAtMouse`，保 Shift 选区锚）；程序/语义聚焦（`EditSemantic`、保焦）仍走命名 `FocusControl`。
- 组合（裁决 1）：`compositionString != ""` 仅延续已有 owner——组合活跃期间 `press` 不激活任意新框；A→B 切换由既有 `Editor(session,node,…)` 换主段先结清 A（`CommitRequested/DiscardRequested` 清零 → `Suspend` → `ReleaseEditFocus` → `NoteEditClosed`，草稿留节点）。
- 滚出/失焦分类（裁决 3）：非组合完全滚出有效视口 → `Suspend + ReleaseEditFocus`、**无 `Confirm(false)`**、草稿/非法/冲突态保留、`ActiveEditorWindowRect` 清空；组合期间滚动经 `ClampScrollAgainstActiveComposition` 限制（保 ≥1 单位可见，退化即整段暂缓）；隐藏/不可用走既有 `Suspend` 路；普通失焦（点外/Enter/Esc/Close）结算合同不变。单行 Enter、多行 Return 换行、多行 Ctrl+Return 确认、只读原生预过滤逐字保留。
- 结算：`state.CommitRequested/DiscardRequested` 在无原生调用时由 funnel 的 passive 结算分支完成（不触原生、不抢焦点）。
- 兼容：`UiControls.Edit` 旧入口在非 opt-in 域行为逐位不变；`Adapter.ContractTests` 独立道不动。

### D4a 组合输入滚动与编辑代理边界

1. **滚动宿主归属（L5-C）**：`UiSession.ActiveEditorScrollViewport`（`NoteEditClosed` 一并清空）。引擎每 pass 以局部位记录**最外含活跃编辑节点的 `<Scroll>` 视口**（`IsNodeInside(entry.Node, ActiveEditNode)`，绘制下序天然先遇最外；嵌套取最外并集即覆盖全部祖先滚动区）；`DrawEntries` 完成后写回会话。旁侧不含编辑器的 `<Scroll>` 永不冻结。
2. **滚轮入口前置暂缓（L5-A，RW 1.7 `_pendingScroll` 延迟链的唯一前置点）**：`UiLayoutEngine.Draw` 在 `TakePopupWheelIfCovering` 之后（弹窗优先保持）调用 `UiControls.TakeCompositionWheelIfAnchored`——`ModernTrack ∧ ScrollWheel ∧ Composing ∧ ActiveEditState ∧ 编辑框仍与有效 clip 相交 ∧ 指针落在该滚动视口` 时**整档 `Use()` 消费**：Begin/End 均不见该事件，pending 链不累积，候选窗锚点不失。首次激活的 Mousedown pass 即填好视口归属，用户打拼音前就绪。
3. **完整框钳制硬化（L5-B）**：`ClampScrollAgainstActiveComposition` 改「保**完整框**在视口内（四边全含），框大于视口/已出界/退化 → **整段暂缓 `return from`**」，删除 1px 细缝；引擎调用点加 `IsNodeInside(entry.Node, ActiveEditNode)` 只钳制含活跃框的容器——覆盖 1.6 同步语义与程序化 `ScrollOffsetOverride` 等非滚轮改位的最后防线。
4. **向上点击 A←B 普通失焦结清（雷区 2）**：`Edit<T>` 现代代理早退分支中，被顶替的旧聚焦框按 `DriveEditor` blur 同构结算——`!Composing ∧ IsFocusLost` 时经**同一 `Request` 资格委托**`Confirm(false)`（写权与资格链完整，不绕 funnel）；否则 `Suspend`；随后 `ReleaseEditFocus`/条件 `NoteEditClosed`、区域脏化、画壳返回。`Request` 本地函数提前至判门之前定义。
5. **confirm/blur 收尾帧不重调原生（雷区 3）**：`DriveEditor` 透传 `ctx`+`format`；现代轨下结算后 `!focus ∧ !Focused ∧ !composing` → 画壳返回，不再白调 `TextField`——同帧 A/B 交接严格 ≤2 原生 ID。
6. **外壳仅 Repaint + 禁用灰度（雷区 4/L4-1）**：`PaintPassiveShell` 首行 `Input.Phase != Repaint → return`（非展示相零绘制/零 `UiFitAudit`/零 `RecordPaint` 污染）；文本色改 `Resolve(IsInputDisabled(node) ? Disabled : Neutral)`，与兼容轨禁用外观无漂移。
7. **弹窗覆盖态（雷区 5）**：`covered` 早退改条件——非现代轨原样早退；现代轨未聚焦或指针相 → 画壳返回（底层壳保持可见，不再整页消失）；现代轨聚焦且非指针相（Layout/Repaint/KeyDown）→ 落入原生维持道，RW 1.7 `DropFocusOfUndrawnField` 绝不误清焦点，指针事件照常被弹窗层拦截不外漏。
8. **死码清理**：全仓零调用的 internal `UiControls.IsEditorProxyActive` 删除（守卫单槽/代理判定不依赖它）。

## D5 下拉闭态摘要（裁决 8③；`UiChoiceSource.cs` / `UiBindingEndpoints.cs` / `DropdownWidget.cs`）

- `UiChoiceSummary`（public readonly struct：Caption/Index/Missing）；`OptionsDescriptor.TryCountFromCaptured/TrySummaryFromCaptured` 虚探针（private 嵌套类，不入公开面）；`ChoiceDescriptor<T>` 在缓存列表上定位当前项、仅翻译一条 caption；`UiBindingPresentation.PeekCaptured` 不触发同步。
- `DropdownWidget.PointerRegions` 与闭态 `Draw` 优先摘要（静态 `<Choice>` 行同样走字段级摘要——PATCH1 item 5 修正其 selectable 取 `IsWritable(ValueKey)`，与绑定路径/基线 `Observe(_ => endpoint.Writable)` 同源）；**PATCH1 item 6：空列表回退基线全读早退**（发布空 OptionHelp、关自有弹层、先于任何盒体绘制返回），摘要路径绝不绘空框；无缓存表示 → 原全读逐字回退。开态/提交/选项帮助/实时资格不动。

## D6 三层编译表 + 可靠边界剔除（裁决 7①②；`UiLayoutEngine.cs` / `Pipeline.cs`）

- `PlacedEntry` 三族分层不变；`DrawContextForEntry` 既有 region/event 代际缓存承担稳态去重解析；动态 `CanExecute`（ResolveDisabled）与 `CancelBind` 每 pass 现读，绝不冻结。
- 视口剔除（PATCH1：门 = `ModernTrack`）：仅 `repaintDraw && StaticPointerPass` 时判定；`ReliablePaintWindowBounds` 接受内建纯框白名单（`UiPaintProven` 精确 CLR 匹配）、显式 `PaintClip` 区域、clip 束缚的 scoped 容器（子树整段跳过用 `SubtreeCount`）；`PaintClip == null`/custom 永不剔除；`DeferClippedDisplay="false"` 与无隔离后端原路径；弹层存续 `StaticPointerPass=false` 天然豁免。

## D7 键控 FitAudit（裁决 8②；`UiFitAudit.cs`）

- 门 = `CompiledEntryScope`（引擎在现代域 walk 内置位；PATCH1 起随 `ModernTrack`）；键 = 元素路径 + 文本 + rect 宽高 + 字体 alias/size + purpose + **捕获到的环境 token（按值相等入键；环境不可捕获=不缓存，1.7 实时后端每请求实查）** + colour + 单行标志 + 审计代次；命中即零测量零重报；独立 `UiTextRun.Draw`、popup、draft、Dev 采样逐请求实查；`Enabled` 转换/`Reset`/容量满 → 代次前进整体失效；有界 4096。

## D8 扫描器修复（裁决 8①）

FlStubCoverageProvider.GetTypeFromReference 沿嵌套 TypeReference 的 ResolutionScope 读取外层命名空间与逐层类型名，生成例如 c:Verse.LoadedLanguage+KeyedReplacement 的键，与引用侧 Get-ReferencedTypeKey 保持一致。

## 验证策略

既有验证覆盖双目标 Release/Dev、核心和适配器合同、宿主、net472 可用性、桩覆盖、许可与隐私。真实游戏检查另见[已观察的结果与仍未通过的输入行为](tasks.md)。
