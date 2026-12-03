## MODIFIED Requirements

### Requirement: FL08-CARRIER 单载体与版本轴明确
独立包 coahuilite.ferritelib SHALL 仍是直接引用消费者的默认载体：直引 C# 模组声明匹配目标的独立 FL 前置、不捆绑第二份公共 DLL，并在入口 Require 已测 [min,max)；游戏 modDependencies 不能表达 FL API 区间。仅按 FL09-MANAGED-* 受管协议合格的 Embedded 容器 SHALL 可携带官方同目标运行库作为候选，其候选载荷不进入普通扫描目录；既有直引模组不自动参选，作者主 DLL 仍在 Assemblies 正常扫描。0.9 SHALL 支持 1.6/net472 与 1.7/net10.0 双目标，保 1.6 默认编译入口与显式 1.7 入口，Neutral 非游戏目标，0.8.x 已转为稳定不再维护且无正式 release，开发方向全面进入 0.9.x；Api、About modVersion、VersionPrefix major/minor SHALL 一致（0.9.0）。目标选择、staging 拒绝与闭合包内容见场景。

#### Scenario: 运行环境有两份 DLL
- **WHEN** Require 枚举已加载载体
- **THEN** 给可读冲突诊断，不能依加载序默认为消费者选中正确版本

#### Scenario: 同一包按游戏版本选择
- **WHEN** 双目标包分别由1.6与1.7读取
- **THEN** 每次只选择匹配TFM及游戏目标的那一份DLL
- **AND** 单目标包不公告缺失版本，不靠根目录或跨版本回退补缺
- **AND** 独立 FL 游戏包中的公开 DLL 按实际目标放在 `1.6/Assemblies/FerriteLib.UiKit.dll` 或 `1.7/Assemblies/FerriteLib.UiKit.dll`；双目标包可同时含两份，但同一游戏的有效 LoadFolders 只选自身目标，不在共享根放另一份 DLL，不把 net10 重标为1.6或让1.7静默载入net472
- **AND** 单目标包只公告实际包含的游戏版本，双目标包公告并准确选择两者

#### Scenario: 构建产物与目标标签不符
- **WHEN** stager或export收到错误TFM、非匹配配置或不同源码身份的双目标载荷
- **THEN** 在替换交付前拒绝，原完整包保持
- **AND** 不修改标签、删除校验或复制游戏依赖以冒充支持
- **AND** staging／export 检查真实程序集 configuration、TFM、目标游戏引用及来源身份，不仅信路径、XML标签或调用参数；双目标载荷有相同源码身份；目标错误、缺项或来源不相容在替换已交付包之前拒绝

#### Scenario: 闭合包内容与版本收据
- **WHEN** 构建或导出独立 FL 的闭合发布包
- **THEN** 包为 About/About.xml、LoadFolders.xml、LICENSE、version.txt 与所选目标的 DLL，版本收据区分各目标真实配置／身份
- **AND** 不带 PublishedFileId、PDB、游戏程序集或游戏内容，不加 Def/Patch/Languages/textures；InformationalVersion 的源码身份不是兼容轴

#### Scenario: 公开消费取实际发布资产
- **WHEN** 消费者取公开消费载体
- **THEN** 取实际发布资产，本地 fixed input、工程分支、未来 tag/mainSHA 与发布不能互冒
- **AND** 普通 Release 构建或归档不等于游戏／双版本原生验收

#### Scenario: 受管候选与独立直引包的扫描位置
- **WHEN** 受管 Embedded 候选与独立直引包同时存在
- **THEN** 独立直引包仍在目标 Assemblies 由游戏正常扫描，受管候选载荷不放入普通扫描目录、经准入边界发现
- **AND** 受管候选不改变模组 packageId 或游戏级依赖，不透明转换为选举参与者
- **AND** 独立包须为官方 coahuilite.ferritelib，嵌入须为 FL 官方提供且受管协议合格的同目标容器（非放入普通扫描目录即可抢先绑定的裸 DLL）；不合格载体拒绝并诊断

## ADDED Requirements

### Requirement: FL09-MANAGED-SINGLE 单合格提供方直通
当前目标只有一个合格提供方——仅协议版独立 FL，或无独立时仅一份合格嵌入——系统 SHALL 在校验目标、发布身份与声明的兼容范围后直接使用该运行时，不进行选举。仅协议版独立 FL 时普通直引仍依既有条件、不变成受管；只有嵌入时不要求独立包。校验失败 SHALL 拒绝并给出可诊断信息。

#### Scenario: 单份合格嵌入无独立
- **WHEN** 玩家未安装独立 FL，当前目标仅一份合格嵌入且目标/发布身份/兼容范围校验通过
- **THEN** 直接放行该嵌入运行时供宿主首次绑定，不选举、不要求独立包

#### Scenario: 仅协议版独立 FL 直接用
- **WHEN** 当前目标只有协议版独立 FL（无嵌入候选），目标/发布身份/兼容范围校验通过
- **THEN** 直接使用该独立运行时，不选举；普通直引仍依既有条件，不变成受管

#### Scenario: 唯一提供方不合格
- **WHEN** 唯一提供方（独立或嵌入）的目标、发布身份或兼容范围校验失败
- **THEN** 拒绝放行并输出指明失败原因的诊断，不静默回退到另一套运行时

### Requirement: FL09-MANAGED-UNIQUE 多提供方唯一运行时
存在多个有效提供方（多份嵌入，或独立与嵌入并存）时，系统 SHALL 在首次解析公共 FL 类型前汇集有效目录中的提供者与消费者约束，只放行一个兼容的公共运行时。独立包身份、装载顺序与副本数 SHALL 不赋予优先权。若消费范围无共同兼容载体（即使尚未绑定），SHALL 拒绝受影响页面、不启第二套运行时、给出提供方/需求/原因并保原生入口，不凭先到裁决。唯一的是运行时，不是所有宿主共用一个会话。

#### Scenario: 多嵌入交换装载顺序
- **WHEN** 多份嵌入模组以不同装载顺序启用
- **THEN** 仍只放行同一个兼容公共运行时，各宿主窗口独立，不凭先到/包身份/数目裁定

#### Scenario: 独立与嵌入并存
- **WHEN** 独立包与一份或多份嵌入同时有效
- **THEN** 汇集双方约束后只放行一个兼容运行时，保住已有独立版直引作者

#### Scenario: 无共同兼容载体（尚未绑定）
- **WHEN** 多个有效提供方的消费范围无共同兼容载体，且尚未发生绑定
- **THEN** 拒绝受影响页面、不启第二套运行时，给出提供方/需求/原因诊断，原生入口仍可用，不凭先到裁决

### Requirement: FL09-MANAGED-ANCHOR 进程级首次放行点
无独立 FL 时，多份嵌入各自携带的极小引导桩 SHALL 共享同一有效的进程级首次放行点，同一目标只在参与消费者首次绑定前裁决一次；后到引导 SHALL 沿用结果。不同宿主窗口 SHALL 不共享 session。

#### Scenario: 多桩共一锚点
- **WHEN** 无独立 FL，多个嵌入引导桩在同一冷进程先后执行
- **THEN** 它们共享同一进程级首次放行点，只产生一次放行决定，后到的桩沿用同一决定

#### Scenario: 窗口会话独立
- **WHEN** 同一进程内多个宿主窗口各自打开页面
- **THEN** 各窗口持有自己的 UiSession，不共享会话，尽管共用唯一运行时

### Requirement: FL09-MANAGED-DISCOVERY 宿主原生发现保留
受管宿主的作者主 DLL 及其 Mod、Def、Comp、需早期发现的补丁与相关类型 SHALL 留在目标 Assemblies，由游戏正常扫描、登记到真实内容包并发现；这些类型在扫描/注册/构造阶段所需依赖 SHALL 不要求先解析 FL。只把确实依赖 FL 的视图置于普通扫描之外，从已登记宿主明确进入；SHALL 不延迟整个模组再手工补回原生登记。

#### Scenario: 无独立 FL 原生宿主仍被发现
- **WHEN** 玩家未安装独立 FL，受管宿主模组启用
- **THEN** 游戏正常发现其原生 Mod/Def/Comp/补丁并登记，原生设置入口可用，无需先解析 FL

#### Scenario: 受管视图从宿主进入
- **WHEN** 作者从已登记宿主打开依赖 FL 的视图
- **THEN** 该视图经明确进入路径首次绑定被放行的运行时，不靠移出初扫目录再手工登记

### Requirement: FL09-MANAGED-DEGRADE 不可替换绑定降级
当旧版独立 FL 已被直引模组加载且版本不满足受管模组范围、绑定不可替换时，受管宿主 SHALL 拒绝加载第二套运行时，受管页面 SHALL 不进入，并输出指明提供方、需求与原因的可诊断信息；既有原生设置入口与宿主其他功能 SHALL 仍按原条件可用。

#### Scenario: 不可替换不兼容绑定
- **WHEN** 旧独立 FL 已加载且版本不满足受管范围、绑定不可替换
- **THEN** 不启第二套运行时，受管页面不入并给出诊断，既有原生设置入口仍可用

### Requirement: FL09-MANAGED-AMBIGUITY 同发布异载荷拒绝
同一发布标识出现不同有效载荷且无法消歧时，系统 SHALL 明确拒绝该歧义发布，受影响进入 SHALL 不发生、不启第二套运行时，并输出诊断（列出发布标识、目标/配置、相关提供方与载荷内容指纹），SHALL 不以路径排序、先后或副本数裁定哪份为真。

#### Scenario: 同发布号两份不同载荷
- **WHEN** 同一发布标识对应两份不同有效载荷且无法消歧
- **THEN** 拒绝整个歧义发布，受影响进入不发生、不启第二套运行时，并给出列明提供方与指纹的诊断，不依路径排序/先后/数目选一份

### Requirement: FL09-MANAGED-BOUNDARY 准入边界仅元数据
发现与准入边界 SHALL 只交换判兼容和进入所需的元数据，SHALL 不在作者程序集重新公开一套同名 UiKit 公共类型，SHALL 不传递活动 UiSession、可变注册表或引擎句柄。成功绑定后作者 SHALL 仍用原有 UiHost/UiSession 操作自己的窗口。

#### Scenario: 边界只交换元数据
- **WHEN** 宿主与准入边界交互以判定兼容并进入
- **THEN** 只交换元数据，不重导出公共类型、不传活动会话/注册表/引擎句柄

#### Scenario: 绑定后作者自持窗口
- **WHEN** 首次绑定成功
- **THEN** 作者用原有 UiHost/UiSession 操作自有窗口，唯一的是运行时而非共享会话
