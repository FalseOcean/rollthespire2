# 達弗：跨幕分配與遺物選項

達弗是 0.115.0 原版唯一的共享池遠古，可能出現在第二幕或第三幕。**被分配到某幕只表示進入該幕候選池，不保證遇到他。** 下列機率以全解鎖原版環境為基本，見 [[default-environment]]。

## 分配以後，還要抽取身份

世界生成依次處理第二、第三幕：先決定是否把達弗分配到第二幕；若未分配，再決定是否分配到第三幕。分配後即從共享池移除，不會再進入後面的幕。

| 結果 | 分配機率 | 最終遇見機率 |
| --- | --- | --- |
| 第二幕 | 1/2 | 約 1/8 |
| 第三幕 | 1/4 | 約 1/16 |
| 兩幕都未分配 | 1/4 | — |

例如分配到第二幕後，達弗與歐洛巴斯、佩爾、特茲卡塔拉共同組成四位候選，再抽本幕實際遠古。

## 兩幕的遺物池

兩幕共有七件基本候選：

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

{{relic:PANDORAS_BOX}}在遊戲修正會清空玩家牌組時不可用。

第二幕額外加入{{relic:ECTOPLASM}}、{{relic:SOZU}}、{{relic:PHILOSOPHERS_STONE}}和{{relic:VELVET_CHOKER}}，通常有 **11 件常規候選**。第三幕不再有{{relic:ECTOPLASM}}和{{relic:SOZU}}，保留{{relic:PHILOSOPHERS_STONE}}與{{relic:VELVET_CHOKER}}，通常有 **9 件**。

## 洗牌與{{relic:DUSTY_TOME}}分支

遊戲先從各候選組中選一件，再打亂所得遺物。原版中每組只有一件，但仍執行隨機選擇，推進達弗自己的事件隨機狀態；預測不能省略這些調用。

隨後有等機率的兩種結果：**保留前三件**，或**保留前兩件並在第三位置加入{{relic:DUSTY_TOME}}**。{{relic:DUSTY_TOME}}不參與常規洗牌，其出現率直接是 **1/2**。它可以和兩件指定常規遺物同時提供，不能再加第三件常規遺物。

若有 n 件合法常規候選，指定一件的出現率是兩個分支的平均值：**(3/n + 2/n) ÷ 2 = 5/(2n)**。因此預設第二幕約 **22.7%**，第三幕約 **27.8%**；移除{{relic:PANDORAS_BOX}}等候選後須重新計算。

## RT2 可以檢查到哪一層

RT2 可以指定達弗所在幕、提供某件遺物或多個遺物同時提供。{{relic:DUSTY_TOME}}進入選項時，還會根據目前玩家的 Rewards RNG 與合法遠古卡牌池準備內容；**篩選它被提供，不等於篩選其內部卡牌**。共同隨機原理見 [[why-predictable]]，身份、資格與選項的區別見 [[ancient]]。

選定{{relic:ASTROLABE}}或{{relic:PANDORAS_BOX}}後，還可以指定轉化結果。目標、張數和前面的轉化對結果的影響，見[[transform|轉化組合]]。
