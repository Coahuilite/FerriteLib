# Design — DP2' + DP6'

## As-built and independence

基线 `8900cdd4c11414ef20017d4381d6331eb019cab8`：`UiTextFont.cs` 的 UiTextRun 构造每次按 purpose 短路求 paired Supports；`UiTextFonts.For`、区域/role 环境核对及 fit 使用该结果。`Neutral/UiTextMetricsCache.cs` 的 Writable 深复制共享字体桶后，满 512 清全部 widths/heights。`UiRegionSnapshot.cs` 的 Choices 总按 index 复制；`UiBindingEndpoints.cs` 的 ChoiceDescriptor.CaptureBoxed 总复制，读取再做类型擦除和 `UiChoiceSource` label 解析。现有合同保障真实测量/选择、旧 author 条件；反复复制与全清是实现成本，不是新合法性条件。

CA：降低稳定界面中不产生新事实的重复工作，同时保持 native 与独立 author 的真实行为。
FR2a：按实际 paired ruler/drawing 和用途判断有效字体；FR2b：只复用真实有效尺量；FR6：交付外层不可变选项仍保真实类型、值、文字、帮助和当前 getter/翻译时机。
DP2a 是 Session 所属不可变能力快照；DP2b 是每字体/用途双代尺量桶及诚实环境验证；DP6 是显式不可变选项/只读类型擦除。FR2a → DP2a；FR2b → DP2a、DP2b（lower triangular）；FR6 → DP6（独立）。PV 是实际目标 renderer、输入资源与作者声明；没有新增全局缓存或将诊断作为调度权威。

## Paired capability snapshot and bounded cache

只对库内已知固定能力的 ruler/drawing（包括明确单层透明尺规观察与库内转发包装）按实际 owner 引用与 purpose 复用能力结果；透明观察仍不改测量及环境鲜问。未声明固定能力的普通实现按原短路顺序鲜问，不能从对象 identity 推断其能力不变。预设字体不探测 numeric capability；无 Session 的公共 Resolve 仍直接读取。快照仅含依赖身份／目的的布尔结果，不持有诊断、字体资源或字号数据；Session 每用途一个槽，切换借用 execution 或 Dispose 撤销。不把 fit fallback 报告搬入快照，所有实际 Resolve 仍按原诊断边界上报。

尺量缓存以字体/用途及环境精确匹配为准。每桶最多 512 个 (text, optional wrap width) 问题；新条目进入 probation，重复命中提升至最多 256 个 protected 条目。满时仅淘汰最旧 probation；protected 满时提升会降级最旧 protected（之后仍可再提升）。热点命中不触发整桶清空。共享候选桶在插入或提升前复制完整有序状态，原事务不被候选改写；环境变化或 null 按原要求撤销整桶，不能把数值存活误作环境有效。所有 API 可用于 net472。

## 1.7 ruler evidence and honest boundary

本机编译引用与已验证的 1.7.5014 rev1195 源码快照逐程序集匹配（Assembly-CSharp、UnityStubs、RimWorld、Waylith）。实际类型和调用链：

- Assembly-CSharp / Verse/Text.cs: Font setter 包含 TinyFontSupported，CurFontStyle 选择 public fontStyles 并设置 alignment/wordWrap；CalcHeight/CalcSize 将 StripTags 后的文本交给真实 GUIStyle。
- UnityStubs / UnityEngine/GUIStyle.cs: public font、FontIndex、fontSize、fontStyle、padding、imagePosition、richText、clipping、contentOffset、fixedWidth/Height；CalcSize/CalcHeight 以 FontIndex/size/style/wrap width 调用 GuiBackend.Current.MeasureText；无 backend 时 FallbackMeasure 只依赖公开 FontIndex、有效 size、文本、width 与固定内部表，再加 padding。无 image 的 Verse 文本途径不访问 image 资源。
- UnityStubs / UnityEngine/Font.cs: public GameFontIndex（可触发注册）、fontSize/ascent/lineHeight、dynamic、HasCharacter/GetCharacterInfo；FaceNames、font bytes、注册状态不可公开读取，textureRebuilt add/remove 空实现。字体名/实例地址与相同三项 metrics 不能证明 glyph advances 仍相同。
- RimWorld / RimWorldWaylith/Imgui/ImGuiGuiBackend.cs: public MeasureText、FontMetrics、LineSpacing、RegisterFont、UnregisterFont、SetTextLanguage、SetMatrix。私有 host 与 textLayout；SetMatrix 修改 TextLayout.Scale；实际 TextLayout.AdvancesFor 以 host.FontGeneration、font/style/size/Scale 为依据。ImGuiHost.FontGeneration 虽公开在 host 本身，但从实际 backend 没有公开 owner 入口；SetTextLanguage 更新 locale/generation、字体注册/释放亦变更 native 字体。无法以后端引用、当前语言、fontIndex、ascent、atlas 或 GUI.matrix 替代该内部真实版本。Waylith.dll 实际导出 Waylith.Text.ShippedFont、FallbackFont、FontFallbacks；FontFallbacks.For 还依赖 system fonts 和 preferred languages，Invalidate 清内部 chain，无可供本尺规消费的完整 generation。

因此，对真实非 null 后端（stock 或自定义）仍返回 null，保持区域鲜问收据与旧鲜算合同。不为缺失字段反射 host，不用硬编码代次。仅当 GuiBackend.Current 为 null（GUIStyle 的实际确定性 fallback）才可用内建闭合函数的真实输入建立可比较令牌：effective alias、FontIndex、effective size、style/图文选择以及 padding，另记录当前语言目录及可观测样式字段以保守失效。当前 style 通过已有 CurFontStyle ruler 入口取得（其 getter 应用当前 alignment/wrap，与 1.6 capture 一致；实际测量另设固定 anchor/wrap）。无 backend 时未注册字体数据和 matrix 不参与该函数；实际 backend 出现即撤销整个令牌。该边界不为 1.7 游戏绘制声称完整环境或性能。RW1.6 的 CaptureUnityEnvironment 与原签名保持。

## Explicit immutable choices

`UiImmutableChoices<T>.From(IReadOnlyList<UiChoice<T>>)` 对普通列表按 index 防御复制一次，不曝露 backing，空列表使用该闭合类型的 Empty；本类型再次传入则返回原引用。不可变性只涵盖 choice 外层序列及其 struct fields，不深克隆 T（区域作者仍提供 detached immutable payload）。Region builder 保留封存后的实例；绑定 capture 对该显式类型复用，对其他 getter 列表维持原复制合同。类型擦除通过只读限定长度的视图保真实类型转换和顺序，不另造同一列表；已无需翻译且合法的擦除序列可供 UiChoiceSource 直接读取，含 TextKey 仍在原时机翻译。空、值/选项独立通道、普通 getter 调用、tracked equality callback 及请求行为不改变。

`ExpectedEditorPresetFallback` 已是 `UiDiagnosticLogOptions` 的强类型公开属性，继续归 public-unstable。原预设限制的首条输出、累计计数、关闭摘要及其他诊断路径不改。API 分级由现有 tier guard 从文档分类并独立 pin Stable；不得为新类型调整 Stable 或新增单测、case、probe。
