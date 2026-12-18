# 达弗：跨幕分配与遗物选项

达弗是 0.115.0 原版唯一的共享池先古，可能出现在第二幕或第三幕。**被分配到某幕只表示进入该幕候选池，不保证遇到他。** 下列概率以全解锁原版环境为基础，见 [[default-environment]]。

## 分配以后，还要抽取身份

世界生成依次处理第二、第三幕：先决定是否把达弗分配到第二幕；若未分配，再决定是否分配到第三幕。分配后即从共享池移除，不会再进入后面的幕。

| 结果 | 分配概率 | 最终遇见概率 |
| --- | --- | --- |
| 第二幕 | 1/2 | 约 1/8 |
| 第三幕 | 1/4 | 约 1/16 |
| 两幕都未分配 | 1/4 | — |

例如分配到第二幕后，达弗与欧洛巴斯、佩尔、特兹卡塔拉共同组成四位候选，再抽本幕实际先古。

## 两幕的遗物池

两幕共有七件基础候选：

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

{{relic:PANDORAS_BOX}}在游戏修正会清空玩家牌组时不可用。

第二幕额外加入{{relic:ECTOPLASM}}、{{relic:SOZU}}、{{relic:PHILOSOPHERS_STONE}}和{{relic:VELVET_CHOKER}}，通常有 **11 件常规候选**。第三幕不再有{{relic:ECTOPLASM}}和{{relic:SOZU}}，保留{{relic:PHILOSOPHERS_STONE}}与{{relic:VELVET_CHOKER}}，通常有 **9 件**。

## 洗牌与{{relic:DUSTY_TOME}}分支

游戏先从各候选组中选一件，再打乱所得遗物。原版中每组只有一件，但仍执行随机选择，推进达弗自己的事件随机状态；预测不能省略这些调用。

随后有等概率的两种结果：**保留前三件**，或**保留前两件并在第三位置加入{{relic:DUSTY_TOME}}**。{{relic:DUSTY_TOME}}不参与常规洗牌，其出现率直接是 **1/2**。它可以和两件指定常规遗物同时提供，不能再加第三件常规遗物。

若有 n 件合法常规候选，指定一件的出现率是两个分支的平均值：**(3/n + 2/n) ÷ 2 = 5/(2n)**。因此默认第二幕约 **22.7%**，第三幕约 **27.8%**；移除{{relic:PANDORAS_BOX}}等候选后须重新计算。

## RT2 可以检查到哪一层

RT2 可以指定达弗所在幕、提供某件遗物或多个遗物同时提供。{{relic:DUSTY_TOME}}进入选项时，还会根据当前玩家的 Rewards RNG 与合法先古卡牌池准备内容；**筛选它被提供，不等于筛选其内部卡牌**。共同随机原理见 [[why-predictable]]，身份、资格与选项的区别见 [[ancient]]。

选定{{relic:ASTROLABE}}或{{relic:PANDORAS_BOX}}后，还可以指定变牌结果。目标、张数和前面的变牌对结果的影响，见[[transform|变牌组合]]。
