# Spec Delta — explicit immutable choice sequence

## MODIFIED Requirements

### Requirement: FL08-PROJECTION 选择与展示投影共用实际通道
`UiChoice<T>` SHALL 携 text/value/helpRef/textKey；value 与 choices 可共享同一 binding key 而不通道碰撞。
tracked Choices/Options SHALL 在受跟踪计算内防御封存外层列表并冻结实际使用项属性，不延后可变读取到 Draw；普通列表保持原复制行为，只有已显式封存的 UiImmutableChoices<T> 可按原引用采用。
required item equality 由作者给出。BindTracked 展示 output 的可选 equality 可抑制同结果发布但不得保留旧依赖；
int/string/bool 用既定政策，其他 output 未给政策时保守公告成功重算，不暗选深相等／引用相等。
presentation 内读同步版本，外部 full read 读当前；bounded prefix 只加 Count／所需索引，不替 getter 消除其投影成本。

#### Scenario: choice caption 相同而 typed value 不同
- **WHEN** 两项提供同文案及不同真实值
- **THEN** 选择仍保真实值身份，观察不按 caption 合并它们
- **AND** 同key的当前值和choices保持各自通道

## ADDED Requirements

### Requirement: FL09-IMMUTABLE-CHOICES 显式封存选项可复用
0.9 public-unstable `UiImmutableChoices<T>` SHALL 提供只读、有序、固定外层序列，普通 `IReadOnlyList<UiChoice<T>>` 工厂输入防御复制一次，已封存实例直接复用，空值有明确空实例。保 Text、Value、HelpRef、TextKey，不深克隆任意 T；区域的真实 detached immutable payload 条件仍适用。region Choices builder 和 binding capture SHALL 允许直接采用该显式序列，普通列表继续原防御复制；不能以匿名 read-only interface 或相同引用推定未采用列表 immutable。类型擦除和纯 label 投影 MAY 只读复用，不省略真实需要的翻译、typed equality、合法 getter、请求或 qualification。原 Value/Choices 独立渠道、键、绑定类型与时机不变。

#### Scenario: 同一实例进入两个合法封存入口
- **WHEN** 作者传入已显式封存的序列
- **THEN** 两入口可保持其原 immutable 实例，不再复制全部元素
- **AND** 可变列表仍封存，带 TextKey 的选择仍按当前翻译环境解析，实际 value 请求保持原语义
