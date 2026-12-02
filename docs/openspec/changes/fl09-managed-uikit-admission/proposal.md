# Proposal

> 候选，尚未采用或发布。此变更修改[现行公开作者合同](https://github.com/Coahuilite/FerriteLib/blob/757241a1eda955b856322f3d2cd42e2527bafc46/docs/openspec/specs/policies/public-authoring/spec.md)，与暂停的透明选举分开评审。

## Why

玩家未安装独立 FL 时，作者模组仍要保住原生设置入口并能从那里打开 UiKit 页面。现行 `FL08-CARRIER` 只允许独立包 `coahuilite.ferritelib` 分发 `FerriteLib.UiKit.dll`、消费者不捆绑第二份，无法表达「显式受管宿主」这一新作者路线；已暂停的透明选举又缺可靠的首次解析前入口。需要一条独立的受管准入合同：让 UiKit 管辖其使用的库版本、首次绑定与运行时生命周期，模组继续拥有自己的业务、存档与窗口。这是新增作者模式，不是把既有直引二进制透明改造为选举参与者。

## What Changes

- **MODIFIED `FL08-CARRIER`**：分发排他性放宽为「独立包仍是直引消费者默认载体；仅按受管协议合格的 Embedded 容器可由第三方模组携带官方同目标运行库作为候选，其载荷不放入普通扫描目录」。**语义保全**原要求：核心义务留正文（≤500 字），原三个场景（运行环境有两份 DLL／同一包按游戏版本选择／构建产物与目标标签不符）名与原 WHEN/THEN 保留，具体目标选择／staging／闭合包条件归回场景作 AND 或补专属场景；原数值、TFM、包内容、范围/版本、构建身份/拒绝、旧入口不降低。直引消费者继续独立前置、不捆绑第二份公共 DLL。
- **ADDED `FL09-MANAGED-SINGLE`**：单合格提供方（仅协议版独立 FL，或无独立时仅一份合格嵌入）→校验后直接用，不选举；仅独立时普通直引依既有条件、不变成受管。
- **ADDED `FL09-MANAGED-UNIQUE`**：多个有效提供方→决出唯一兼容公共运行时；不凭先到/包身份/数目；无共同兼容载体（即使尚未绑定）则拒绝受影响页面、不启第二套、保原生入口；唯一的是运行时，不是共享会话。
- **ADDED `FL09-MANAGED-ANCHOR`**：无独立时多桩共一有效进程级首次放行点（首次解析公共类型前）；不同宿主窗口不共享 session。
- **ADDED `FL09-MANAGED-DISCOVERY`**：宿主原生 Mod/Def/Comp/需早期发现的补丁留目标 Assemblies 正常扫描登记；只把依赖 FL 的视图置于普通扫描之外，从已登记宿主明确进入。
- **ADDED `FL09-MANAGED-DEGRADE`**：旧直引绑定不可替换且不兼容→不启第二套运行时，受管页面不入，既有原生设置入口仍可用，输出可诊断。
- **ADDED `FL09-MANAGED-AMBIGUITY`**：同发布标识不同有效载荷无法消歧→明确拒绝＋诊断，受影响进入不发生/不启第二套，不以路径排序/先后/数目裁定。
- **ADDED `FL09-MANAGED-BOUNDARY`**：发现/准入边界只交换判兼容与进入所需元数据；不重导出公共类型；不传活动 UiSession/可变注册表/引擎句柄。
- 不改变：独立直引、纯 XML/视觉、原生早期发现兼容；不把透明接入设为可用；不承诺已实现的锚点/API/算法；未选定新 ABI、未实现排序器、未发布嵌入包。

## Capabilities

### New Capabilities

无。本 change 在既有能力 `policies/public-authoring` 内新增保证，不新建能力页。

### Modified Capabilities

- `policies/public-authoring`：`FL08-CARRIER` 分发排他性放宽（MODIFIED，语义保全原三场景）；新增 FL09-MANAGED-* 受管准入保证（ADDED）。

## Impact

- 受影响合同：公开作者入口与采用承诺（载体分发/版本轴/准入）。真实 caller → entry → consumer：作者宿主 Mod（已登记）→ 受管准入边界（仅元数据）→ 唯一公共运行时首次绑定 → 作者 UiHost/UiSession 操作自有窗口。
- 关联现行规格：`policies/public-authoring` 的 FL08-CARRIER；与 FL08-GROWTH（正向路线）、FL08-EXTENSION-BOUNDARY（部分采用合法）一致，不需修改。
- 与已暂停透明选举的关系：本 change 不采用 `fl09-embedded-carrier-election` 的 FL09-ADMISSION/ELECT/AUTHORITY 透明选举条文；旧案保留暂停状态、重开条件与既有历史实验证据，并链接本 change。
- 公开/原生/跨库影响：新增作者发布模式；独立直引、纯 XML/视觉作者不增加启动要求。接受门为真实 1.6/1.7 first-bind（见 tasks.md），本候选未通过、未发布。
- 与官方 CLI 2.2.0 strict 实测对照：已暂停选举草案的 MODIFIED `FL08-CARRIER` 丢掉上述三个原场景（ERROR）、ADDED `FL09-ADMISSION` 缺场景（ERROR）。本候选 MODIFIED 语义保全三个原场景（名与原 WHEN/THEN 保留、具体条件归场景），每条 ADDED 均含 WHEN/THEN 场景，不以一个 ADDED 暗改 current。
- 官方 OpenSpec 2.2.0 已识别本候选的 7 条 ADDED 和 1 条 MODIFIED。受管接入的真实 1.6／1.7 首次绑定、原生发现与页面操作仍待[实机验收](tasks.md)。