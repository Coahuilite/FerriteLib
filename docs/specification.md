# FerriteLib 0.9.x 现行规格

## 版本、载体与接入

`0.9.x` 的现行合同分别覆盖 RimWorld **1.6／net472** 和 **1.7／net10.0**。保留 1.6 默认编译入口；1.7 使用明确选定的原生引用，不从版本标签补推实际可用性。新原生开发面向当前 1.7 命名空间与 API，不锁小构建号；`0.8.x` 独立保留。

- **安装和出包：** [FL08-CARRIER](openspec/specs/policies/public-authoring/spec.md#requirement-fl08-carrier-单载体与版本轴明确)是现行单载体、目标选择和版本语义的唯一正文。[双目标变更](openspec/changes/fl09-dual-target-carriers/proposal.md)保留 2026-11-14 的采用与实施入口。构建、归档、实际载入及原生操作各自取证；任一目标的结果不代签另一目标。
- **内嵌路线（候选）：** [显式受管宿主准入](openspec/changes/fl09-managed-uikit-admission/proposal.md)单独评审：仅一份合格嵌入时拟校验后直接使用，多个有效提供者才选出唯一公共运行时。[透明选举](openspec/changes/fl09-embedded-carrier-election/proposal.md)仍暂停。嵌入尚未发布；普通 C# 直引继续使用独立前置，纯 XML 作者不增加启动要求。

## 已采用的执行与工具接缝

[开发工具连接](openspec/specs/contracts/developer-tools/spec.md)覆盖可选 Tools、agent 语义访问、同源 headless、作者文档、prepare、动态布局输入和原 window-cost 接缝；签名与用法在[连接指南](development/0.9/tools.md)。普通单一载体含休眠工具能力，不要求第二份 Dev 库；既有 Stable、部分采用、原观察和独立合法入口保持。独立 Tools 持脱机图形宿主、游戏内工具和虚拟舞台，FL 只持中立接缝。

中立窗壳、选择注记控制、同源坐标命中及可选非提交预算已进入本线。原 page／provider／MeasureAndArrange 和纯读条件保持；[实现记录](openspec/implementation.md#stage-evidence)分别列隔离 Native17 消费、Game17 构建、真实游戏宿主及物理输入／IME 的证据。规格定义承诺，[开发映射](openspec/implementation.md)持实际实现、偏差和产物身份。

[Trace／legacy-fit](openspec/specs/contracts/observation-boundary/spec.md)于 2026-10-29 通过[观察隔离变更](openspec/changes/isolate-observation/proposal.md)采用；采用、固定产物和原生接受分别记录。

2026-11-11采用的[事件分层变更](openspec/changes/fl09-event-tiering/proposal.md)已并入现行的展示执行、结构、绑定及保留1.6 adapter能力页；实现与验证进度由该change清单及开发映射分别记录。

WO-FL09-RETAINED-DISPLAY-20261111 r2 选中的[显式区域保留](openspec/changes/fl09-retained-regions/proposal.md)
已正式采用到下列唯一 current 能力页，**适用0.9，r3 已放行实现**。完整表示的源边界证明可省区域纯派生，
不是跳过原生输入或实际 Repaint；Value／Choices 为独立通道，纯 Build 不借旧 reader 补资料。
Paint 延期须有实际 effective clip／全部输出 footprint 证明，layout rect 不相交不够。
未变生产源不得把逐字段重算移进 capture。整个新增闭包已定 Public-unstable，
[接口约定](openspec/specs/contracts/presentation-execution/region-api.md)对应实际 Public-unstable 导出和执行源码。
普通 Release 候选与 managed 检查不等于原生验收；[任务状态](openspec/changes/fl09-retained-regions/tasks.md)与
[实现账](openspec/implementation.md#fl09-retained-regions)区分采用、代码与实机证据。

WO r8 的 [Repeat 声明身份补充](openspec/changes/fl09-repeat-declarations/proposal.md)已正式采用，
**适用0.9显式区域；r9已放行这一增量，源码候选／既有检查与原生验收分列**。
唯一新行为归[结构 FL09-REPEAT-DECLARATIONS](openspec/specs/core/structure/spec.md#requirement-fl09-repeat-declarations-未变声明不因值或开合递归重建)：
完备声明依据未变时，值／纯开合引发 full 也不递归重新派生整套相同子身份；
完整 keep 与原[寿命事务](openspec/specs/core/lifetime-recovery/spec.md#requirement-fl09-region-lifetime-表示几何和调度共同成功)保持。
无新 API或通知义务，当前机制／限制见[实现账](openspec/implementation.md#fl09-repeat-declarations)，
固定交付与验收归该补充的 [tasks](openspec/changes/fl09-repeat-declarations/tasks.md)。

## 当前保证与已采用目标分开阅读

2026-11-08的[基础能力change](openspec/changes/fl09-basic-ui-capabilities/proposal.md)已采用、未实施：
显式双轴Scroll、有限正比例缩放／平移画布与随能力交付的输入／取消；原生编辑先留视口外。
通用详情先复用inline，真正交互popup/modal、完整K1及OS桥为后续ADDED。新目标只在change持正文，不从采用推成当前API可用。
旧普通冗余／同值／离页键通知条件保持；当前依赖／提交／观察收敛的[R1修复](openspec/implementation.md#fl09-reliability)
已落源码／隔离构建／既有检查，并有原宽通知caller的准确新载体after-success，待CO／PM接受；旧现场具体pending键仍未唯一定位。
后续顺序见[0.9计划](development/0.9/extension-plan.md)，shader不进基础补齐。

## 组合图与唯一规范归属

    业务模型／独立服务（值、资格、接受、保存）
           ↓ 普通通知或显式 tracked 来源
    绑定与响应 ──[展示执行连接]──→ 同轮展示 → 测量／排列 → paint / hit
           ↑ 一次业务请求                ↑               ↓
           └──────── 交互／编辑 ← 有效几何／实际原生资格
    结构／稳定身份 ─→ 所有能力       属性来源 ─→ 测量输入与外观
                             UI寿命／恢复 ──[更新连接]──→ stage / seal
                             实际主题 ──[帮助连接]──→ 消费者面板
                             观察事实 ──[观察连接]──→ 可选诊断接收者
    共享 Verse adapter 源 → 显式 RimWorld17 目标：事件、窗口资格、文字、坐标与资源
    保留的 RimWorld16 合同／证据：仅按原1.6维护目标使用，不替代1.7接受

Structure／Layout／Semantics／Appearance 是四项平行职责，不是新建四棵树或四个 manager。
同一规则只有下面的一个正文归属；调用图、符号、证据和偏差不另立规则。

| 需要找到的保证 | 唯一正文 |
|---|---|
| 声明、成员、稳定项与 UI／业务身份 | [结构](openspec/specs/core/structure/spec.md) |
| 普通与 tracked、依赖、即时读、批次、Retry／Resume | [绑定与响应](openspec/specs/core/binding-reactivity/spec.md) |
| 当前资格、wheel、capture、请求、共享编辑、精确重叠 | [交互与编辑](openspec/specs/core/interaction-editing/spec.md) |
| 分配、测量、scroll、anchors、共享列、局部与增量发布／full 回退 | [布局](openspec/specs/core/layout/spec.md) |
| 逐属性继承／撤销、活视图、颜色／文字／图像／背景 | [外观](openspec/specs/core/appearance/spec.md) |
| hide／retarget／remove／Close、保留故障展示、逐项释放 | [寿命与恢复](openspec/specs/core/lifetime-recovery/spec.md) |
| bounded diagnostics、R9 facts／budgets、fit | [观察能力](openspec/specs/core/observation/spec.md) |
| 可选Tools、agent语义、同源headless、文档／prepare／cost与虚拟视口接缝 | [开发工具连接](openspec/specs/contracts/developer-tools/spec.md) |
| reader/owner → 一致展示 → 当前执行 | [展示执行连接](openspec/specs/contracts/presentation-execution/spec.md) |
| 0.9显式区域表示／独立choices／纯工作片段与实际Paint（源码候选，原生待验） | [绑定](openspec/specs/core/binding-reactivity/spec.md)、[布局](openspec/specs/core/layout/spec.md)、[展示执行](openspec/specs/contracts/presentation-execution/spec.md)；[接口](openspec/specs/contracts/presentation-execution/region-api.md) |
| definition/style producer → prepare/stage/seal → 所有 Host | [更新连接](openspec/specs/contracts/definition-update/spec.md) |
| opaque topic／Session grace／owned endpoint → 消费者帮助 | [帮助连接](openspec/specs/contracts/help-output/spec.md) |
| callback 分类、实际结果权威、窄观察异常隔离 | [观察连接](openspec/specs/contracts/observation-boundary/spec.md) |
| 原生目标／logical UI、观看分离与借用执行 | [1.7目标与工具接缝](openspec/specs/contracts/developer-tools/spec.md)；[保留1.6 adapter合同](openspec/specs/adapters/rimworld16/spec.md)仅按原目标适用 |
| E1–E5／N1–N3／F1–F3、完整默认用途、K1延后、window默认 | [默认包装政策](openspec/specs/policies/default-wrappers/spec.md) |
| S1–S7、合法采用、版本／兼容、模块／新核心正向路线 | [公开作者政策](openspec/specs/policies/public-authoring/spec.md) |

公开等级唯一权威仍是 [API tiers](api-tiers.md)，签名／constants／optional defaults 仍在
[原位清单](development/0.8/stable-api.txt)。原已导出等级与 Session 范围不变；新区域闭包已导出，等级为 Public-unstable。
`0.8.x @ f25d827` 已冻结为只读历史回退线；`0.9.x` 同时支持 RimWorld 1.6/net472 与 1.7/net10.0。
首次公开基线直接教当前用法；旧内部词汇迁移只作历史参照，不是新作者的升级前置步骤。

## 按读者任务进入

- **普通页面作者：** [settings recipe](consumers/ordinary-settings.md) → S1/S2/S6 → 默认包装。
- **自定义／部分采用：** S3/S4/S5 → 所选能力及其直接连接；本线native用[1.7连接／目标指南](development/0.9/tools.md)，保留1.6 adapter正文不自动承诺1.7行为。
- **区域能力实施／US接线：** [0.9显式接口](openspec/specs/contracts/presentation-execution/region-api.md) → 各 current 区域条款及实现账；选择固定普通 Release，不从版本号推原生通过。
- **修复或扩展维护者：** [来源覆盖](openspec/source-coverage.md) → 对应现行要求 →
  [实现与开放项](openspec/implementation.md) → [手工变更方法](openspec/README.md)。
- **窗口和实际 fit：** [窗口指南](consumers/rimworld-window-layout.md)；应用 breakpoint、筛选／分页和可读尺寸不变成 FL 默认。
- **接包与支持：** [0.9连接／目标指南](development/0.9/tools.md) → [构建／诊断](build-and-debug.md)。
  [0.8消费指南](consumers/consume-from-0.8.0-dev.md)与[0.8发布说明](release-notes/v0.8.0-rc2.md)已转为稳定不再维护且无正式 release，不是0.9安装或发布入口。

被替代正文保内容位于`git show e320e25:docs/archive/specs-before-20261029/INDEX.md`，不是另一套 current。
仍有阅读价值的 counter 导读、真实接入证据和旧版本记录保原身份；旧人验不签当前新行为。
