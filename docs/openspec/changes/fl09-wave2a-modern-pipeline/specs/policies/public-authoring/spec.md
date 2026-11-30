# Spec Delta：扩展边界精确化与新增入口分层（public-authoring）

## MODIFIED Requirements

### Requirement: FL08-EXTENSION-BOUNDARY 部分采用合法（纯构造注入澄清）
消费者 SHALL 可保库外业务和 raw IMGUI；FL 对树内测量／身份／恢复等保证不扩成对任意外部绘制的证明。map-layer/world-space text 永不属 UiKit；**无 uGUI、无反射式 DI 容器、无运行时代码生成**（原「无 reflection/DI/codegen」精确化为此三项），无 manifest 表达式、Def hot-reload、通用业务 undo、虚拟列表或拖放框架承诺。新增能力须走明确完整 scope，不能借文档归并暗建框架。明确允许并鼓励库内与作者侧使用**纯手写构造注入（Pure DI）**与**显式接口依赖倒置（DIP）**：`net472`/`net10.0` 双目标零反射、零额外容器依赖。

#### Scenario: 作者只采用一个 shared editor
- **WHEN** 其他游戏 UI 保持库外
- **THEN** 本编辑器仍按其显式合法 context 工作
- **AND** 不要求把全部窗口、业务或原生调用迁入 FL 才获得该能力保证

#### Scenario: 纯构造注入合法
- **WHEN** 作者通过构造函数显式注入 store、bindings 与 runtime（无反射容器、无 source generator）
- **THEN** 该组织方式属于政策鼓励的合法用法
- **AND** FL 不引入任何反射式解析或运行时生成路径

## ADDED Requirements

### Requirement: FL09-WAVE2A-TIER 现代入口统一归 Public-unstable
Wave 2A 全部新增公开入口 SHALL 按 `docs/api-tiers.md` 归入 **Public-unstable** 并逐项登记：`UiStateStore`、`UiState<T>`、`UiComputed<T>`、`UiExternalSnapshot<T>`、`UiChoiceSummary`、`VerseUiScribe`，以及 `UiBindings`/`UiChoiceEndpoint`/`IUiExecution`/`UiControls`/`UiSession` 上本次新增的成员（既有 `Stable` 签名与默认值零变化）。`FerriteLibApiTierTests` 的类型普查 MUST 保持全分类；harness 允许在既有登记表中新增这些类型的条目，这属于分层登记而非新增测试用例。过渡期内既有 `Stable` 面与 US 现有页面在 Step 2A 完全可编译、可运行；退休窗口按 AGENTS 的两完整后续 minor 规则另行开启。

#### Scenario: 新入口破坏只走 minor 迁移
- **WHEN** Step 2B 需要改变 `UiStateStore` 或代理协议形状
- **THEN** 该变化属于 Public-unstable 的显式迁移范围，不构成 stable 合同破坏
- **AND** `Stable` 层的 `UiControls.Edit`、`IUiExecution.Edit` 等既有入口仍受原窗口保护
