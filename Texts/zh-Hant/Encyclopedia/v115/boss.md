# 頭目與幕變體

> 機制基準：Slay the Spire 2 Beta 0.115.0

RT2 可以篩選第一幕變體、各幕頭目，以及 A10 最後一幕的有序雙頭目組合。這些內容在開局生成，不必到達頭目房後才能知道。

## 幕變體與發現紀錄

| 位置 | 變體 |
| --- | --- |
| 第一幕 | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| 第二幕 | {{act:HIVE}} |
| 第三幕 | {{act:GLORY}} |

0.115.0 中只有第一幕有隨機變體。不同變體有各自的敵人、事件、頭目和其他世界內容。

遊戲先取得已解鎖的第一幕候選。全解鎖且兩者都已發現時，{{act:OVERGROWTH}} 與 {{act:UNDERDOCKS}} 各有 1/2 的機率。

單人遊戲中，已經解鎖、但尚未發現的非預設幕會優先出現。因此剛解鎖 {{act:UNDERDOCKS}} 後，遊戲可能直接選擇它；紀錄為已發現後，再恢復正常隨機。開局設定若已指定第一幕，則使用指定結果。

## 各變體的頭目池

### {{act:OVERGROWTH}}

- {{encounter:VANTOM_BOSS}}
- {{encounter:CEREMONIAL_BEAST_BOSS}}
- {{encounter:THE_KIN_BOSS}}

### {{act:UNDERDOCKS}}

- {{encounter:WATERFALL_GIANT_BOSS}}
- {{encounter:SOUL_FYSH_BOSS}}
- {{encounter:LAGAVULIN_MATRIARCH_BOSS}}

### {{act:HIVE}}

- {{encounter:THE_INSATIABLE_BOSS}}
- {{encounter:KNOWLEDGE_DEMON_BOSS}}
- {{encounter:KAISER_CRAB_BOSS}}

### {{act:GLORY}}

- {{encounter:QUEEN_BOSS}}
- {{encounter:TEST_SUBJECT_BOSS}}
- {{encounter:AEONGLASS_BOSS}}

正常情況下，每幕從對應池的三個頭目中選擇一個，各有 1/3 的機率。{{encounter:WATERFALL_GIANT_BOSS}} 屬於 {{act:UNDERDOCKS}}，不能與 {{act:OVERGROWTH}} 搭配。

頭目抽取與事件、普通遭遇、菁英等內容共享持續推進的世界隨機狀態。變體改變時，候選池以及前面的世界生成步驟也會改變。RT2 會先確定實際變體，再按該變體的世界生成恢復頭目身份。

## A10 的雙頭目

A10 最後一幕先正常選擇第一個頭目，再從剩餘兩個中選擇第二個，二者不會重複。

例如在 {{act:GLORY}} 中，指定 {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} 的基本機率為 **1/3 × 1/2 = 1/6**。順序有意義；RT2 可以分別指定第一、第二頭目，也可以把頭目條件與幕變體一起篩選。

## 第一隻強怪是第幾戰？

種子分析裡可以分開看普通戰和菁英的順序。普通戰開頭有一段弱怪。{{act:UNDERDOCKS}}的第一個強怪在普通戰第四格，{{act:HIVE}}卻在第三格。問號開出普通戰也會往前走一格。一路繞著怪走的話，排在後面的幾組可能整幕都見不到。
