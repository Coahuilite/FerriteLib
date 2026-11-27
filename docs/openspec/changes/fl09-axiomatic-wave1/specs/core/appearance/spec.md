# Spec Delta — paired font capability and measurement

## ADDED Requirements

### Requirement: FL09-FONT-CAPABILITY-REUSE 字体能力依据与尺量环境独立
numeric font resolution SHALL 仅在真实尺规和 drawing 的能力固定且身份相同的范围复用该 purpose 的能力结果。普通未知或可变能力 SHALL 保原鲜问；未请求 numeric font、无 Host 视觉路径、后端切换、原回退及观察合同不新增前提。能力快照 SHALL 不授予测量值有效性。尺量值缓存 SHALL 按真实环境、有效字体、purpose、文字以及 wrap 约束限定；容量满时渐进淘汰而非全表清空。候选增删或提升不得污染已发布上一代；环境改变或无法完整观察 SHALL 撤销旧数值复用，保原同步鲜算和合法区域收据验证。

#### Scenario: 同一固定能力配对反复请求
- **WHEN** 同一 Session 和实际固定能力配对请求同一 purpose
- **THEN** 可复用能力依据，实际 measure/paint 使用同一有效字体，回退事实按原观察边界处理
- **AND** 换 owner 或未知能力时不得沿用旧依据；旧独立入口保持合法

#### Scenario: 容量满或环境不明
- **WHEN** 新问题使有界尺量缓存达到容量
- **THEN** 淘汰局部冷项而不同时清空全部有效项；未变热点可保留
- **AND** 环境无法证明完整时不以能力、字体名或后端 identity 伪造令牌
