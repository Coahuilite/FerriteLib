# FL09 Wave 1 — 字体能力与不可变选项

状态：0.9 Wave 1 分支已授权实施；原 current 合同及 Wave 2 保持不变。本变化不更改同步点、每事件操作次序、业务读取或 native 所有权。

## 实际缺口与边界

- DP2'：`UiTextRun` 在每次 numeric resolution 重问同一对尺规／drawing 的能力；`UiTextMetricsCache` 的单字体／用途第 513 次插入全清。能力、真实尺量环境、尺量值分开，各自只有一个 owner。
- DP6'：`UiRegionValues.Choices<T>` 每次封存列表，即使作者已拥有不可变外层，`UiBindings` 再造展示集合。新增 public-unstable `UiImmutableChoices<T>` 使显式不可变序列可直接强类型传递，不要求跨库反射或重复防御复制。
- 已有 public-unstable `UiDiagnosticLogOptions.ExpectedEditorPresetFallback` 仍是明确的 native output policy；不改变原报告／事实 owner，也不新增配置义务。

实现链是实际 Session/Host context → paired font resolution → environment/measurement cache → layout/fit/paint，以及作者 choice list → region capture 或 binding presentation → 当前 typed selection／label。保持 [appearance](../../specs/core/appearance/spec.md)、[binding](../../specs/core/binding-reactivity/spec.md) 与 [observation boundary](../../specs/contracts/observation-boundary/spec.md) 的原条件。新增类型不进入 Stable 签名；普通列表、普通 metrics/drawing 作者及无 Host 视觉入口仍合法。

完整增量见 [appearance](specs/core/appearance/spec.md)、[binding](specs/core/binding-reactivity/spec.md) 和 [design](design.md)。既有报告、测试与双目标构建只证明其实际范围，不替代真实 1.7 native 验收。
