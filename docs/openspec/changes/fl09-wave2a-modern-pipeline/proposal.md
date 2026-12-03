# FL09 Wave 2A 现代单轨管线：立项提案

状态：**现代执行候选已实现；0.9.x 尚未合线。** 帧模式由 UiHost.DrawFrame 显式传给 DrawCore，手动 Draw 仍走兼容路径。真实 1.7 已观察到组合滚屏暂缓和相邻输入框结算；拖选到框外会提前提交，仍未通过。见[验证状态](tasks.md)和[产品经验](../../../../LESSONS.md)。

开发基线：`0.9.x @ 83e8b7a`。执行条件与各子系统的实现位置见[设计](design.md)。

## Why

基线的三条重复工作路径：

1. `UiHost.DrawFrame` 以 `!repaint` 强制每个 Repaint pass 重入 `SynchronizeCycle`（`UiHost.cs:455`），静止页面付整页布局验证；
2. 全部输入框在每个 pass 无条件调用原生 `Widgets.TextField`（`O(N)` 原生编辑器足迹 + `O(N)` 每控件 `GUIUtility.GetControlID`），1.7 静止页仍产生编辑器字号回退与 `DropFocusOfUndrawnField` 风险面，218 次/帧的原生量字来自 `UiFitAudit.CheckText` 的稳态重复；
3. `DropdownWidget.PointerRegions` 与闭态展示每次命中收集/绘制都全量物化 `UiChoiceSource.Read`（含翻译），US 稀疏选择器另在 `Operate` 内每 pass `.Read().Select().ToArray()`。

本变更采用现代单轨、纯绘制外壳和单一激活原生编辑代理。新增公开入口属于 Public-unstable。Stable 签名及不满足现代执行条件的兼容入口保持原合同；本候选不移除消费者的既有兼容路径。

## What Changes

- **ADDED `FL09-STATE-SIGNAL`**（[binding-reactivity](specs/core/binding-reactivity/spec.md)）：`UiState<T>`、`UiComputed<T>`、`UiExternalSnapshot<T>`、显式所有权的 `UiStateStore`、`UiBindings` 工厂方法、Adapter 层 `VerseUiScribe.Look`（裁决 6 文本约束：禁线程全局单例、禁隐式迁移、`UiComputed`/无写端 `UiExternalSnapshot` 只读、`Scribe` 限明确标量、Saving 只读、LoadingVars 完成后在 owner 上发布）。
- **MODIFIED `FL09-TIERED` 同步边界**（[presentation-execution](specs/contracts/presentation-execution/spec.md)）：取消「每 Repaint 强制双同步」；闭合现代域内允许帧内与跨帧复用，且仅在跳过同步**之前**独立鲜核全部可见外部源版本与度量环境（裁决 4：严禁虚构 1.7 环境相等证明；`CaptureEnvironment == null` 时文字几何只在有限尺规鲜问相等时复用；结构、编译表骨架、静态绘制指令与无文字几何按显式失效条件直接跨帧复用）。未闭合兼容路径（普通 getter 洞、`FreshRepaint` 场景、未知尺规、工具后二次同步、`PreparePage`）保持原合同。
- **MODIFIED `FL09-TIERED` T1 拆轨 + `O(1)` 原生足迹**（presentation-execution）：纯 FL 指针控件静止 pass 零冗余 `Operate`、不逐个 `GetControlID`；适配器固定预留 1 个 FL capture 守卫槽 + 1 个原生编辑槽（未激活 passive 占位、激活由实际原生调用消费、绝不双计）；FL capture 守卫与原生编辑 `hotControl` 绝不互覆盖；无法证明的 S6/1.6 混排路径保留兼容执行（裁决 5）。`HelpRef` 先判命中再读，显式维护旧/新 hover 目标、离开清理与静态鼠标下语言/绑定/几何变更的帮助刷新（裁决 7⑤）。
- **ADDED `FL09-SINGLE-TEXT-PROXY`**（[interaction-editing](specs/core/interaction-editing/spec.md)）：外壳纯绘制 + 每 Host 至多 1 个激活原生编辑代理；代理按 `(execution, Session, mount, node, scope)` 稳定身份（裁决 1：禁全页共名、禁按点击新名）；首次 `MouseDown` 同 pass 交接（裁决 2：绝不提前 `Use()`、不抢 FL capture、不预调 `FocusControl`，真实 scroll/group 内用最终 rect 把原始事件恰好一次交给原生框，保障单击定位与按住拖选）；严格区分滚动遮蔽/隐藏/不可用/移除/Close 与普通失焦（裁决 3：前五类绝不自动提交草稿；非组合完全滚出 → 挂起原生编辑并保留草稿/非法/冲突态；组合期间遮蔽活跃锚点 → 暂缓或限制越界滚动至组合结束；保留单行 Enter、多行 Return 换行、多行 Ctrl+Return 确认与只读预过滤）；未激活外壳必须采用与激活 Editor 一致的有效字体与 padding，且 1.7 经不消费 pending control name 的隔离出口绘制（裁决 7③④）。既有 `UiControls.Edit` 直接入口与适配器合同道保持不变。
- **MODIFIED 下拉闭/开拆分**（presentation-execution + FL09-REGION-SOURCE 衔接）：choices 新增可选轻量闭态摘要契约（`HasChoices` + 当前选中 caption/index/missing），旧源自动回退完整读取（裁决 8③）；开态弹窗、行偏移、选项帮助、提交前实时 `endpoint.Writable` 与成员资格校验完整保留。
- **MODIFIED `FL09-CLIPPED-DISPLAY` 扁平编译表**（presentation-execution）：编译表分三层（布局绘制数据 / 实时交互资格 / 每 pass 生命周期）；动态 `CanExecute` 与 `CancelBind` 绝不冻结；仅对明确声明可靠绘制包围盒的内建标准控件（默认布局框）与显式声明边界的区域启用滚动视口 Paint 剔除，旧 `PaintClip == null` 保持安全，不覆盖 `DeferClippedDisplay="false"` 与无隔离后端（裁决 7①②）。
- **MODIFIED `FL08-FIT`**（[observation](specs/core/observation/spec.md)）：`UiFitAudit.CheckText` 仅对完整捕获绘制参数（文本/rect/字体/purpose/环境/审计代次）的编译条目做键控去重缓存；独立 `UiTextRun.Draw`、popup、draft、后启与 `Reset/Detach` 后首绘保持实查（裁决 8②）。
- **MODIFIED `FL08-EXTENSION-BOUNDARY`**（[public-authoring](specs/policies/public-authoring/spec.md)）：「无反射/DI/codegen」精确化为「无 uGUI、无反射式 DI 容器、无运行时代码生成」，明确允许并鼓励纯手写构造注入（Pure DI）与显式接口依赖倒置。
- **工具链修正**：桩覆盖扫描器沿嵌套类型的 ResolutionScope 解码 Outer+Inner，与引用侧类型键保持一致。消费方应单独核对自己的桩和豁免表。

## Not changed

- `Stable` 面零变化：既有 `BindValue`/`NotifyChanged`/`IUiExecution`/`UiNativeEdit` 等签名、默认值、XML 词表不动；新增类型全部 `Public-unstable`。
- 兼容入口不要求调用者选择现代执行。未满足 ModernTrack 时仍逐 pass 执行；已满足 ModernTrack、但存在普通 getter 的页面可复用同帧结果，不能把这当作跨帧闭合证明。FreshRepaint、独立编辑、FitAudit、多行、IME、只读与 takeover 的既有合同继续适用。
- 不引入后台线程派发器、反射、隐式深比较、`FrozenDictionary`/`CollectionsMarshal`/`static abstract`/无补型 `readonly record struct`/`init`（双目标硬门）。
- 原生符号仍全部留在 `Adapters/RimWorld16/`（`KernelContainmentTests` 围栏，不新增死白名单）。
- 业务时钟（FL08-U5）、同轮一致输入（FL08-U3）、即时资格（FL08-U4）、`FL08-CAPTURE` 释放规则、故障隔离与 `AbortHitPass`、`EndFrame` 清理不弱化。

## Capabilities

- `core/binding-reactivity`：自动记账状态入口 + 闭合域定义。
- `contracts/presentation-execution`：同步边界、事件分派、扁平编译表、下拉闭/开、O(1) 足迹。
- `core/interaction-editing`：单一激活原生编辑代理。
- `core/observation`：键控 fit 审计。
- `policies/public-authoring`：扩展边界精确化。
