# Spec Delta：同步边界、事件分派、扁平编译表与下拉闭/开（presentation-execution）

## MODIFIED Requirements

### Requirement: FL09-TIERED 分层执行按展示周期同步、按事件交互（Wave 2A：取消闭合域 `!repaint` 强制双同步）
分层执行生效的 Host SHALL 以 Repaint 为界划分展示周期：从上一个 Repaint pass 结束起，到下一个 Repaint pass 结束为一个周期。周期边界只由该 Host 收到的事件阶段推出，不依赖额外的帧时钟。周期内每个 pass 分三层执行：

- **T1，每 pass（兼容域）**：控件调用及原生 control ID 顺序、可交互部件的 operate、请求、capture、焦点／编辑／IME、Cancel 发布、帮助声明（仍按 pass 计）、命中层发布、执行资格，SHALL 与逐 pass 执行相同。**闭合现代域**按 FL09-TIERED-DISPATCH 的拆轨条款执行（静止 pass 允许省略无变化的每控件 operate 与逐控件 ID 分配），其余 T1 项不变。
- **T2，每同步点**：布局验证、上下文与主题解析、内容命中几何 SHALL 只在同步点执行。同步点为：周期的首个 pass、**未启用 track 时未闭合域的每个 Repaint pass**（启用 ModernTrack 后同帧 Repaint 不再是强制同步点；跨帧复用仍仅限闭合域）、出现已宣告变化之后的下一个 pass。**闭合现代域**（Host 全部活跃输入均由 `Tracked` 绑定／`UiState`／`UiComputed`／`UiExternalSnapshot`／已闭合保留域覆盖，无未闭合裸普通 getter 洞）的 Repaint pass SHALL 不是强制同步点：若同周期内首个合法 pass 已完成完整同步，且至 `Repaint` 未发生任何业务请求完成、输入状态变化（焦点/草稿/悬停/弹层/滚动）、脏失效、显式 `NotifyChanged`/`Invalidate`、viewport/尺寸/主题/字体环境/语言修订变化、待滚目标或工具语义操作，则 `Repaint` SHALL 直接复用本周期已同步的布局快照与编译结果，不重入 `SynchronizeCycle` 与 `MeasureAndArrange`；进一步地，当上述全部条件与已证明度量环境在跨帧间均不变时，后续帧的 `Layout` 与 `Repaint` SHALL 可跳过布局验证与重排，直接进入编译后扁平绘制与事件派发（跨帧脏驱动复用）。非同步点的 pass SHALL 使用最近一次成功同步的结果。
- **T3，仅 Repaint**：内置展示 wrapper 的纯展示部分，即普通展示读取、格式化、fit 审计与绘制，SHALL 只在 Repaint pass 执行。

已宣告变化包括：
- NotifyChanged、Host 失效（ContentRevision）、节点 MarkDirty、待处理的输入验证；
- 定义、翻译、主题布局或属性修订的改变；
- 可用尺寸或 viewport 的改变；
- bindings、metrics、theme、translation 身份的改变；
- 本周期内业务请求完成；
- **闭合现代域追加**：`UiState`/`UiComputed`/`UiExternalSnapshot` 的脏失效，以及外部源版本鲜核结果（见下）。

**跳过同步之前的独立鲜核（裁决 4）**：宿主在求值任何复用判定**之前**，SHALL 独立鲜读全部可见外部源的廉价版本（含 source 身份相等，不得仅凭数值 `>` 判定）；探测失败进入该源的纯失败机制（R1 语义），不得伪造「未变」，也不得因单源失败阻断其余判定。

**度量复用的诚实边界（1.7 实时后端）**：当底层 `ITextMetrics` 环境返回 `null`（RW 1.7 实时后端 `GuiBackend.Current != null` 不暴露公开 `FontGeneration` 令牌）时，仅在确认本帧/本周期文本内容、可用尺寸、字号样式、主题修订、语言修订、缩放与可见字体表未发生**可观测**变化时，才允许复用当前周期已编译的文字几何；**严禁虚构 1.7 环境相等证明**。文字几何之外的复用面（结构、编译表骨架、静态绘制指令、无文字几何）SHALL 按显式失效条件直接跨帧复用。

未启用任何 track 的 Repaint pass SHALL 先同步再绘制，所以逐 pass 执行与分层执行产生同一像素；启用 track 的页面同帧 Repaint 复用本帧同步结果（普通静默改动改由每帧首个同步 pass 采纳），闭合域另可跨帧复用；复用产生的像素与同步重绘等价（同一编译表）。T3 的省略不是成功绘制，SHALL 不清除 presentation fault，也不替换最后成功的 retained paint。分层执行不改变 FL08-U3 的同轮一致输入，也不让 GUI pass 或 Repaint 成为业务时钟（FL08-U5）。

不可省略的生命周期与安全边界 SHALL 完整保持，不得因跳过 `SynchronizeCycle` 而丢失或延后：兼容域 `cycleOpen` 的 Repaint 收口、`toolOperationAttempted` 后的二次同步、`DisplayRequired` 开关、scroll clamp 与待滚目标生效、`UiRegionSourceFailure`／`UiReactiveFault` 故障隔离与 `AbortHitPass`、`EndFrame` 清理、`PreparePage` 与手工分阶段边界（FL08-SPLIT-PHASE）。

明确采用 FL09-REGION-UPDATE 时，T2 同步 SHALL 鲜验区域边界，但可复用已证明相等的整个区域纯工作／调度片段，而非重复遍历纯后代。原同步时点及 T1 次序不变；未采用消费继续上文普通鲜读条件。新 participant 的纯展示可按其独立合同执行，不把旧 custom Draw 自动移到 T3，也不以保留结果跳过实际需要的 Repaint 提交。

#### Scenario: 同一帧内多个按键，模型未宣告变化（兼容域，原文保持）
- **GIVEN** 分层执行生效，页面含普通 getter
- **WHEN** 一帧内依次到达 Layout、KeyDown、Layout、Character、Layout、KeyUp、Layout、Repaint
- **THEN** 首个 pass 与 Repaint 执行 T2 同步，其余 pass 复用本周期的同步结果
- **AND** 每个 pass 的控件调用、control ID 顺序、焦点与命中层发布与逐 pass 执行相同
- **AND** 只有 Repaint 执行内置展示 wrapper 的普通展示读取与绘制

#### Scenario: 闭合现代域静止帧与跨帧复用
- **GIVEN** 页面全部 value/option 输入 `Tracked`，`TieredEvents` 生效，后端提供展示隔离
- **WHEN** 连续多帧只到达 Layout/Repaint pass，无任何输入事件、脏失效、外部版本变化或环境修订变化
- **THEN** `SynchronizeCycle` 不重入，绘制与命中直接消费已编译结果
- **AND** 一次 `UiState` 写入、一次业务请求完成或任一显式失效使下一 pass 回到同步

#### Scenario: 1.7 实时后端的环境诚实边界
- **WHEN** `CaptureEnvironment` 返回 `null` 且文字条目要参与跨帧复用
- **THEN** 仅当内容、宽度、字号样式、主题修订、语言修订、缩放全部可观测相等才复用文字几何
- **AND** 不产生任何伪造的环境相等令牌；结构骨架与无文字几何仍按显式失效条件复用

#### Scenario: Live 编辑请求在周期中途改变模型
- **WHEN** KeyDown 中原生编辑产生 Live 请求，消费者随后使 Host 失效
- **THEN** 下一个 pass 是同步点，按新输入验证布局
- **AND** 本周期后续事件与 Repaint 使用新同步结果，不等到下一个周期

#### Scenario: 普通 getter 在周期中途静默改变（未闭合域）
- **WHEN** 一个未登记通知的普通值在同一帧的非 Repaint 事件之间改变
- **THEN** 本周期剩余的非 Repaint pass 可以继续使用已同步的几何
- **AND** Repaint 同步时读取当前值并按其绘制
- **AND** 该变化在被同步点读到之前，不被报告为已采用

#### Scenario: Host 长时间收不到 Repaint
- **WHEN** 窗口不显示，只收到非 Repaint 事件
- **THEN** 周期不前进（兼容域）或按显式失效继续可证明复用（闭合域），已宣告变化仍在下一个 pass 同步
- **AND** 复用结果不被当作成功展示，出现真实提交需要时首个合法 pass 鲜读

### Requirement: FL09-TIERED-DISPATCH T1 输入派发拆轨与 O(1) 原生足迹
启用 ModernTrack 的页面 SHALL 把交互输入拆为两条正交轨道（其中普通控件 funnel 的静止 pass 跳过仍以闭合域为门，见本条第 4 款双域门；其余未启用页面保持上条 T1 逐 pass 合同）：

1. **轨道 A — 纯 FL 指针与交互控件**（Button、Checkbox、闭态 Dropdown、稀疏选择器、可点击装饰等，不持原生编辑焦点/IME）：
   - 静止的 `Layout`/`Repaint` pass（无活跃 pointer capture、无本 pass 输入事件、无悬停目标变化、无活跃编辑结算）SHALL 不执行每控件 `Operate`；**PATCH2 悬停限定（保留区域）**：真实 RimWorld 窗口不请求 `wantsMouseMove`，悬停进入/离开只表现为普通 `Layout`/`Repaint` pass——显式保留区域的跳过条件 SHALL 收紧为「当前指针未覆盖该区域节点 **且** 上一 pass 亦未覆盖」；被悬停的节点与刚移出的节点照常执行 `Operate`（悬停高亮、移出清理、静态鼠标下的语言/绑定/几何帮助刷新全部保真），其余未命中节点仍零冗余执行。
   - 仅在真实输入事件（`MouseDown`、`MouseUp`、`MouseDrag`、`MouseMove`、`ScrollWheel`、`KeyDown`、`KeyUp`、`ValidateCommand`/`ExecuteCommand`）或存在活跃 capture／打开弹层／悬停帮助变更时，通过编译后的扁平命中表精确分派至命中目标（及必要的 capture/popup 所有者），保持 FL08-U4 实时业务资格与 FL08-CAPTURE 释放规则；
   - 悬停帮助（`HelpRef`/`HelpRefBind`）SHALL 先以当前鼠标坐标与有效裁剪区域做几何命中判定，仅命中时才读取帮助主题与上下文绑定；SHALL 显式维护旧/新 hover 目标与离开清理，并保证静态鼠标下语言修订、绑定值、几何变更触发帮助刷新（复用既有修订通道，不新增绘制时钟）；
   - 纯 FL 指针控件 SHALL 不再逐控件分配顺序 `GUIUtility.GetControlID`。
2. **轨道 B — 文本编辑控件**：由 `FL09-SINGLE-TEXT-PROXY`（interaction-editing）统一管理。
3. **`O(1)` 固定原生 ID 足迹（PATCH1 帧尾补槽制）**：适配器 SHALL 每 pass 恰好消耗两个原生控制 ID——帧首固定预留 1 槽 FL capture 守卫（passive `GetControlID`）并清零本 pass 编辑器消费标记；真实 `TextField`/`TextArea` 调用发生时由该原生调用自身消费编辑槽（1 个顺序 ID）；帧尾（绘制派发结束、`EndFrame` 与任何后续同回调原生控件之前）若编辑槽未被消费，SHALL 补 1 个轻量 passive `GetControlID` 占位。四连拍恒为 2：空闲 `1+0+1`、首次 `MouseDown` 激活 `1+1+0`、聚焦持续 `1+1+0`、失焦 `1+1+0` 或 `1+0+1`——绝不双计、绝不缺计，不依赖任何未经证实的原生重载。编辑代理保持在其真实 scroll/clip 位置。FL capture 守卫与原生编辑 `hotControl` SHALL 绝不互相覆盖（守卫只在真实 FL capture 期占用 `hotControl`，编辑焦点走命名焦点）。无法证明足迹等价的 S6 嵌入/1.6 混排路径 SHALL NOT 启用本制，保留逐控件 `PrepareControl` 兼容执行与既有顺序。
4. **双域门（PATCH1 item 1）**：`ModernTrack`（Host 显式 opt-in ∧ TieredEvents ∧ 展示隔离后端 ∧ 固定槽执行声明）门控本条的 O(1) 足迹、轨道 A 中**显式保留区域**（region participant）在静止 pass 的 `Operate` 跳过、`FL09-SINGLE-TEXT-PROXY`（含 `UiControls.Edit` 的纯绘制外壳）、可靠边界视口剔除、组合滚动钳制、键控 fit 审计，以及**同帧 `Layout → Repaint` 复用**；`ModernClosedDomain`（track ∧ presentation 接入 ∧ 全部 value/option `Tracked`，无普通 getter 洞）额外门控**跨帧**同步复用（兼容域语义的 Repaint 收口让位）与普通控件 funnel 的静止 pass 跳过。普通 getter 页启用 track 后，其静默改动的采纳时钟从「每 Repaint」变为「每帧首个同步 pass」；未 opt-in 页面逐位保留「Repaint 先同步再绘制」原合同。

#### Scenario: 静止帧零 Operate 与恒定 ID 足迹（四连拍，PATCH1）
- **GIVEN** 启用 ModernTrack 的页面含 20 个纯 FL 控件与 15 个未激活输入框（普通绑定亦可）
- **WHEN** 依次出现空闲 pass、首次 `MouseDown` 命中某输入框的 pass、聚焦持续 pass、失焦 pass
- **THEN** 每 pass `GUIUtility.GetControlID` 总消耗恰为 2（守卫 + 编辑器槽的原生调用或帧尾补位，绝不双计）
- **AND** 保留区域的每控件 `Operate` 在静止 pass 为零；任一真实事件 pass 按原次序分派至命中目标与必要所有者，实时资格在动作前复查

#### Scenario: 普通 getter 页启用 track 的每帧同步（PATCH1）
- **GIVEN** 页面含普通 getter 且 Host 启用 `ExperimentalModernPipeline`（track 成立、闭合域不成立）
- **WHEN** 一帧内依次到达 Layout 与 Repaint
- **THEN** Layout 完成整合同步，同帧 Repaint 直接复用其快照与编译表
- **AND** 下一帧 Layout 重新同步并采纳静默普通改动（跨帧复用与 Repaint 收口让位仍仅限闭合域）

## ADDED Requirements

### Requirement: FL09-CLOSED-DROPDOWN 下拉闭态轻量摘要与开态懒生成
choices 源 SHALL 支持可选的轻量闭态摘要契约：`HasChoices` 资格 + 当前选中项 `Caption`/`Index`/`Missing`；旧源（无法廉价回答者）SHALL 自动回退完整读取路径，行为与现状一致：

- `DropdownWidget.PointerRegions` SHALL 仅声明触发区矩形与轻量 `HasChoices` 资格，闭合态不再于每次命中收集时调用完整 `UiChoiceSource.Read` 构造全部选项与文案；
- 闭态 `DropdownWidget` 仅读取当前选中值对应的显示文案（摘要命中时）与 `HasChoices` 走纯绘制；仅在弹窗打开时或点击触发打开瞬间物化完整 `UiImmutableChoices<T>` 选项列表并翻译选项文案；
- 写入时仍即时校验 `endpoint.Writable` 与业务成员资格；开态弹窗、行偏移、选项帮助发布完整保留。

#### Scenario: 闭态下拉零全量物化
- **GIVEN** `OptionsBind` 源提供 `UiImmutableChoices<T>` 或 presentation 已缓存列表
- **WHEN** 下拉保持关闭且页面静止或重绘
- **THEN** 选项 getter 不被调用，翻译仅发生一次（当前选中项 caption）
- **AND** 点击打开的瞬间完整列表被物化并驱动开态弹窗

### Requirement: FL09-FLAT-TABLE 三层扁平编译表与可靠边界视口剔除
布局引擎在脏同步完成时 SHALL 将有效节点树编译为紧凑扁平条目表（`net472`/`net10.0` 均可用的零装箱条目形式），条目字段按三层分离：①布局与绘制数据（矩形、预解析样式链、静态/缓存禁用态外观投影、坐标相对偏移、滚动容器区间范围、**绘制包围盒 `PaintBounds` 与 `FrameProven` 可靠性标记**）；②实时交互资格（动态 `CanExecute`／禁用资格、`CancelBind`——真实输入触发或兼容路径每 pass 鲜读，**绝不冻结进编译表**）；③每 pass 生命周期（命中层发布、hover/help、上下文代际）。稳态 `Repaint` 与指针命中查询 SHALL 直接消费编译表，避免每 pass 重复 `DrawContextForEntry`、重复递归容器树与重复解析不变属性。业务执行前的动态 `CanExecute`／禁用资格（FL08-U4）在真实输入触发时仍即时复查业务权威，不由编译展示表替代业务拒绝权。

默认滚动视口剔除：对 `FrameProven` 的内建标准控件（绘制包围盒默认等于布局框，或由显式 `PaintClip` 扩充）与显式声明边界的区域，当滚动容器/裁剪栈的有效可见视口（`effective clip`）与条目绘制包围盒完全不相交时，稳态 `Repaint` SHALL 直接跳过该条目的 Paint 提交（滚出视口的不可见元素零绘制开销）；滚入视口的首个 `Repaint` 立即恢复提交。未声明可靠边界者（`PaintBounds == null`、旧自定义 `IUiWidget.Draw`）SHALL 保持原绘制安全边界不剔除；`DeferClippedDisplay="false"` 与无隔离后端 SHALL 保持原路径；确有超出布局框装饰（外发光、负边距徽章）的自定义控件 SHALL 可通过显式元数据/接口声明 `AllowPaintOverflow`（退出自动框裁剪）或包含溢出的 `PaintClip`。

#### Scenario: 滚动容器外条目零绘制
- **GIVEN** 启用 ModernTrack 的 Scroll 内 200 个 `input/button` 编译条目
- **WHEN** 可见视口只覆盖其中 8 个条目的绘制包围盒
- **THEN** 其余 192 个条目的 Paint 提交为零
- **AND** 其动态 `CanExecute` 资格仍只随真实输入即时复查，不被编译表冻死

#### Scenario: 未知边界旧控件不受剔除影响
- **GIVEN** 第三方自定义 widget 未声明任何绘制边界
- **WHEN** 其布局框滚出可见视口
- **THEN** 它继续按原绘制安全边界执行（越界装饰不被误剪）
