# Spec Delta：键控 fit 审计（observation）

## MODIFIED Requirements

### Requirement: FL08-FIT fit 报告不同于必要测量
legacy fit SHALL 默认为 disabled，MaxReports48、Tolerance1.5逻辑单位；Attach 不自动 Enable，Detach 禁用并清 sinks，Reset 清 findings。订阅 Host 使用自身 scope／metrics／budget，不被 legacy globals 接管，style fallback 独立于 text enable。实际 metrics／paint 不是可忽略 observer；legacy optional sink 的普通异常隔离依[观察连接](../../contracts/observation-boundary/spec.md)。

**Step 2A 追加（键控稳态审计）**：`UiFitAudit.CheckText` SHALL 从稳态热路径撤出为**键控去重**：仅对处于编译条目审计作用域（`BeginElement` 包裹的绘制条目）的重复检查建立缓存，键完整捕获绘制参数——文本、rect（宽/高）、字体（alias+有效字号）、purpose、环境 stamp、单行标志与**审计代次**；命中即不再调用原生量字、不再重报。审计代次在 `Attach`/`Detach`/`Enabled` 转换与 `Reset` 时前进，旧键整体失效。缓存容量有界，超界回落实查，不得把「未缓存」谎报为「已验证无溢出」。独立 `UiTextRun.Draw`、popup 选项行、draft 反馈、后启订阅与 `Reset/Detach` 后首绘 SHALL 保持每请求实查。

该撤出消除无变化稳态帧中的重复原生量字（Wave 1 实测 218 次/帧），同时不丢失任何真实文本溢出与字号回退发现：每个键在其代次内首次出现必实查。`FL09-EXPECTED-EDITOR-FALLBACK` 语义不变；随着未激活文本框退出原生 `TextField` 调用，静止页面自然不再重复触发编辑器字号回退。

#### Scenario: 稳态帧零量字
- **GIVEN** fit 审计已启用，页面为闭合现代域且无脏同步
- **WHEN** 连续 Repaint pass 重绘同一批编译条目
- **THEN** 每个（文本,rect,字体,purpose,环境,代次）键至多一次原生测量；后续帧零测量零重报
- **AND** 新出现的键（文本、宽度、字体或代次变化）当帧即测即报

#### Scenario: Reset 后首绘保持实查
- **WHEN** `UiFitAudit.Reset()` 或 sink 后启后再次绘制完全相同的文本条目
- **THEN** 审计代次已前进，首绘执行真实测量并按需报告
- **AND** popup / 独立 `UiTextRun.Draw` / draft 路径不受键控缓存影响，逐请求实查
