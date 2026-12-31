# 佩爾：三個候選池與不均勻權重

佩爾從三個位置各提供一件遺物。第一個選項從固定池中抽取，第二個受牌組影響並帶權重，第三個取決於是否已有事件寵物。下列池和機率以 0.115.0 原版為基本，環境說明見 [[default-environment]]。

## 第一位置：固定三選一

{{relic:PAELS_FLESH}}、{{relic:PAELS_HORN}}、{{relic:PAELS_TEARS}}始終參與，各 **1/3**。

## 第二位置：出現條件與權重

{{relic:PAELS_WING}}和{{relic:PAELS_GROWTH}}始終參與。另外兩件需要滿足這些條件才會出現：

- {{relic:PAELS_CLAW}}：目前牌組至少有 **3 張可附魔「黏糊」的防禦牌**。僅有防禦標籤還不夠，牌也必須符合附魔規則。
- {{relic:PAELS_TOOTH}}：目前牌組至少有 **5 張可正常移除的牌**。

{{relic:PAELS_WING}}與符合條件的{{relic:PAELS_CLAW}}、{{relic:PAELS_TOOTH}}各有 **2 份權重**，{{relic:PAELS_GROWTH}}只有 **1 份**。因此這不是四件等機率抽取：

| 兩件條件遺物是否可用 | {{relic:PAELS_WING}} | {{relic:PAELS_CLAW}} | {{relic:PAELS_TOOTH}} | {{relic:PAELS_GROWTH}} |
| --- | --- | --- | --- | --- |
| 兩件都不可用 | 2/3 | 0 | 0 | 1/3 |
| 只有{{relic:PAELS_CLAW}}可用 | 2/5 | 2/5 | 0 | 1/5 |
| 只有{{relic:PAELS_TOOTH}}可用 | 2/5 | 0 | 2/5 | 1/5 |
| 兩件都可用 | 2/7 | 2/7 | 2/7 | 1/7 |

即使只想篩選{{relic:PAELS_WING}}，也應填寫另外兩件的真實條件：它們參與候選池，會把{{relic:PAELS_WING}}的機率從 **2/3** 改為 **2/7**。

## 第三位置：有沒有事件寵物

沒有事件寵物時，{{relic:PAELS_EYE}}、{{relic:PAELS_BLOOD}}、{{relic:PAELS_LEGION}}各 **1/3**。已有事件寵物時，{{relic:PAELS_LEGION}}不再參與，{{relic:PAELS_EYE}}與{{relic:PAELS_BLOOD}}各 **1/2**。

第一幕密林的{{event:BYRDONIS_NEST}}可以給予{{card:BYRDONIS_EGG}}。**蛋仍在牌組裡就已算事件寵物，無須孵化**，因此到佩爾時{{relic:PAELS_LEGION}}已不可用。休息處孵化後獲得的{{relic:BYRDPIP}}也是事件寵物，這項狀態仍然成立。

## 填寫的是目前前提

RT2 的目標是希望提供哪些遺物；{{relic:PAELS_CLAW}}、{{relic:PAELS_TOOTH}}、{{relic:PAELS_LEGION}}的出現條件是到達佩爾時的前提。勾選「可用」並不要求抽中那件遺物，而是決定實際候選池。即使不篩選{{relic:PAELS_LEGION}}，持有蛋也必須計入這一前提。目標和前提的區別見 [[ancient]]，共同隨機原理見 [[why-predictable]]。
