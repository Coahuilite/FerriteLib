# Spec Delta：外壳纯绘制 + 单一激活原生编辑代理（interaction-editing）

## ADDED Requirements

### Requirement: FL09-SINGLE-TEXT-PROXY 单一激活原生编辑代理
FL SHALL 分离「N 个输入框的静态外观呈现」与「最多 1 个正在编辑输入框的原生 OS 文本/IME 权威」，把原生文本控件开销从 `O(N)` 降到 `O(1)`（静置 0，编辑中 1）：

1. **未激活态（全部未聚焦输入框，含单行与多行）**（PATCH1：本条与下述协议门在 **ModernTrack**，普通绑定页同样生效；外壳绘制内聚于 `UiControls.Edit` 漏斗自身，故任何经该入口的输入框零样板获得本能力，FL 内建控件不再各自重复绘壳）：
   - 100% 由 FL 扁平绘制管线纯绘制背景、边框、当前文本（或已保存的未提交/非法草稿文本与下划线反馈）与裁剪文本；
   - **文本内缩取真实编辑器样式**（`CurTextField/CurTextAreaStyle` 的 `padding + contentOffset`，水平**与竖直**；无该能力时回落主题 spacing 并记一条样式回退诊断），使静置外壳与激活后原生光标**同位**，杜绝点击瞬间跳字跳光标；
   - 1.7 扁平纯绘制 SHALL 经不消费 pending control name 的隔离文本出口（`backend.DrawText`）；激活分支（含原生 `Edit` 调用）绝不包裹隔离；
   - 不调用 `GUI.SetNextControlName`、`GUI.FocusControl`、`Verse.Widgets.TextField` 或 `Verse.Widgets.TextArea`；
   - 参与滚动视口剔除与纯 FL 扁平命中表；不触发 1.7 原生编辑器字号回退告警。
2. **代理身份（裁决 1）**：每 Host 至多 1 个活跃原生编辑代理，按 `(execution, Session, mount, node, scope)` 保持稳定逻辑身份；**禁止全页复用同一名称**（RW 1.7 `ConsumeNextControlName` 按 `(name, occurrence)` 映射持久 ID，共名必串号），**禁止按点击生成新名**（`GUIUtility.GetStateObject` 静态表无移除，新名泄漏 `TextEditor` 状态）。
3. **激活条件与首次点击/拖选交接（裁决 2）**：当且仅当某输入框满足以下任一条件时进入激活态并独占代理：
   - 鼠标左键 `MouseDown` 命中且通过实时输入资格检查（非 disabled / 非遮挡 / 允许输入；只读框允许聚焦以便选区与复制，按 FL08-READONLY 拦截改写）；
   - 程序/语义操作显式请求聚焦（`EditSemantic`、校验失败保留焦点）——另走命名焦点路径；
   - 当前已持有焦点，或正在进行 OS IME 组合输入（`compositionString.Length != 0` 仅延续已有组合 owner，不激活任意框）。

   **首次 `MouseDown` 交接合同（PATCH1 收紧）**：激活判定 SHALL 只做可靠排列、主键、未消费、有效 clip、层级与外部 `hotControl` 预检；**绝不提前 `Event.Use()`、不抢 FL capture、指针激活绝不预调 `GUI.FocusControl`**；在真实 nested scroll/group 内用最终 draw rect，把原始 `MouseDown` 事件在同一 pass 恰好一次交给原生 `TextField`/`TextArea`（`SetNextControlName` → 原生调用在同一次适配器执行内完成），由原生 `TextEditor` 依原始事件自设 `keyboardControl`/`hotControl`/光标索引并启动按住拖选。指针激活与程序/语义聚焦经请求上的内部标志区分（公开 Stable 签名不变）：`GUI.FocusControl` 仅保留给程序/语义路径（`EditSemantic`、保焦续用），因为对指针激活预调 `FocusControl` 会重置原生选区锚、破坏 Shift+按下拖选。后续 `MouseDrag`/`MouseUp` 即使指针移出矩形仍路由原 owner，并按 raw `MouseUp` 释放。
4. **激活态生命周期与 1.6/1.7 焦点安全**：
   - 代理激活期间，在每个 `Layout`、输入事件与 `Repaint` pass 均稳定调用同一固定身份的原生 `TextField`（单行）/`TextArea`（多行），确保 RW 1.7 `GUI._fieldsDrawnThisPass` 持续登记该唯一代理，不被 `DropFocusOfUndrawnField` 误清焦点；
   - A→B 切换 SHALL 先按 FL08-EDIT 政策完成原编辑器的失焦/草稿状态结算（未完成 IME 组合先尊重原生取消/提交边界），再将唯一代理切换至新目标，使用其自身稳定逻辑身份，避免旧 `TextEditor` 光标/选区残留串入新框；
   - 失焦（点击外部、Enter 确认、Esc 取消、窗口关闭或目标移除/隐藏）后释放原生焦点并立即停止调用原生编辑器，该框回归纯 FL 扁平绘制；失败路径 SHALL 清理 pending focus 且不触碰他窗。
5. **滚出视口与失焦分类（裁决 3）**：严格区分**滚动遮蔽、隐藏、不可用、移除、Close** 与**普通失焦**，前五类 SHALL NOT 自动提交草稿：
   - 非组合期间编辑中条目**完全滚出有效视口** → 挂起原生编辑（停止原生调用、释放键盘焦点）并保留草稿/非法/冲突态，绝不自动 blur 提交、绝不静默丢失编辑中文字；
   - **组合输入期间**若滚动会遮蔽活跃编辑锚点/候选窗 → **保持活跃编辑框完整可见，或整段暂缓滚动至组合结束**（PATCH3 收紧，不缩成 1px 细缝；RW 1.7 `DrawTextFieldChrome → GuiToDevicePoint → TextInputBridge` 不钳位候选窗，禁止画假框或假钳位）。实现合同：因 1.7 `GUI.EndScrollView` 把滚轮 delta 记入 `_pendingScroll`、下一 pass `BeginScrollViewImpl` 在原生 Push **之后**才把覆盖值交给宿主回调，暂缓 MUST 在滚轮入口（任何 `BeginScrollView` 之前）整档消费事件——仅当激活框位于某 `<Scroll>` 内且指针落在该滚动视口（其最外祖先滚动视口）时；包含活跃框的容器另以「完整框可见/退化整段暂缓」钳制兜底（1.6 与程序化改位），不包含活跃框的旁侧滚动区不受影响；
   - **弹窗开态（PATCH3）**：底层未激活输入框的外壳 SHALL 保持可见（不再随让位逻辑整页消失）；向上点击使聚焦框被树上更早字段顶替时，被顶替框 SHALL 按普通失焦结算（经同一资格/请求通道 `Confirm(false)`，组合中除外），且 confirm/blur 收尾帧 SHALL NOT 再调用原生 `TextField`/`TextArea`（维持 2/2/2/2 原生足迹）；纯绘制外壳 SHALL 只在 `Repaint` 相提交，并按禁用态解析 `Disabled` 文本色，杜绝非展示相多余绘制与量字；
   - 保留单行 Enter 确认、多行 Return 换行、多行 Ctrl+Return 确认（`FL08-TEXT`/`FL08-EDIT` 语义不变）与只读原生预过滤。
6. **不降级边界**：继续完整遵守 `FL08-READONLY`、`FL08-EDIT`、`FL08-TEXT`、`FL08-TAKEOVER` 与既有 `EditSemantic<T>` 合同；既有 `UiControls.Edit` 直接入口与适配器独立合同保持不变。
7. **消费者共享入口（PATCH2 item 2）**：FL SHALL 提供 Public-unstable 静态助手 `UiEditShell.PaintInactive(rect, ctx, shown, multiline)`，与漏斗外壳共用同一段实现（Editor-purpose 有效 run、按请求样式实查的真实编辑器内缩、1.7 隔离出口、样式缺失时回落诊断）。消费者（如 US Phase 2B 稀疏框）把未激活外观迁入自身纯 `Paint` 道时 MUST 经该入口绘制，以保证区域 `Paint` 外壳与漏斗外壳逐像素一致，杜绝悬停/离开瞬间 2–3px 水平跳动。

#### Scenario: 单击即定位光标并可按住拖选
- **GIVEN** 一个未激活输入框的纯 FL 外壳与一个已就绪的原生代理槽
- **WHEN** 鼠标左键 `MouseDown` 命中该框且资格通过
- **THEN** 同一 pass 内以最终 rect 恰好一次调用原生 `TextField`，原始事件由原生 `TextEditor` 消费
- **AND** 光标定位于点击处；按住拖动即开始选区；松手 `MouseUp` 即使出框仍结束在代理上

#### Scenario: 未激活文本框零原生足迹
- **GIVEN** 页面含 15 个输入框、无任何框聚焦
- **WHEN** 连续多帧静止与重绘
- **THEN** `Widgets.TextField`/`TextArea` 调用为 0、`SetNextControlName`/`FocusControl` 为 0、1.7 编辑器回退告警为 0
- **AND** 各框外观与激活 Editor 的有效字体、padding 一致，点击瞬间无跳字

#### Scenario: 组合中滚轮入口暂缓（PATCH3）
- **GIVEN** ModernTrack 页面，某 `<Scroll>` 内输入框持有激活代理且 OS 组合进行中，编辑框完整可见
- **WHEN** 指针位于该滚动视口内连打滚轮
- **THEN** 滚轮事件在滚轮入口（任何 `BeginScrollView` 之前）被整档消费，`_pendingScroll` 不累积该 delta，编辑框与候选窗锚点保持原位
- **AND** 不包含该编辑框的旁侧 `<Scroll>` 与组合结束后的滚轮照常滚动

#### Scenario: 编辑中被滚出视口保留草稿
- **GIVEN** 某框持有活跃代理、存在非法或未提交草稿、无进行中的 IME 组合
- **WHEN** 滚轮把该框完全滚出有效视口
- **THEN** 原生编辑挂起，键盘焦点释放，草稿/非法/冲突态完整保留，不产生任何业务写入
- **AND** 若该框处于组合输入中，滚动被暂缓或限制到组合结束，候选窗不被截断
