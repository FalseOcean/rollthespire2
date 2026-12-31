# オロバスの分岐候補、{{relic:SEA_GLASS}}、条件付きの選択肢

フールのタングルグラスを探したいなら、まず{{relic:SEA_GLASS}}を引き、その対象キャラクターがちょうどフールである必要があります。オロバスの3枠にはそれぞれ別のルールがあります。以下はスタンダードモードでの確率です。プレイ環境は [[default-environment]] へ。

## 1枠目は特殊な候補を決めてから3個のうち1個を引く

{{relic:ELECTRIC_SHRYMP}}と{{relic:GLASS_EYE}}は常に候補に入ります。3個目の候補は **1/3** の確率で{{relic:PRISMATIC_GEM}}、**2/3** で{{relic:SEA_GLASS}}です。それから3個のうち1個を等確率で引きます。

| レリック | 最終的に提示される確率 |
| --- | --- |
| {{relic:ELECTRIC_SHRYMP}} | 1/3、約33.33% |
| {{relic:GLASS_EYE}} | 1/3、約33.33% |
| {{relic:SEA_GLASS}} | 2/9、約22.22% |
| {{relic:PRISMATIC_GEM}} | 1/9、約11.11% |

この4個はいずれも出る可能性があり、そのうち{{relic:SEA_GLASS}}は{{relic:PRISMATIC_GEM}}の2倍出やすくなっています。

### {{relic:SEA_GLASS}}は対象キャラクターもランダム

ゲームは先に、アンロック済みのほかのキャラクターから1人を抽選します。1枠目で{{relic:SEA_GLASS}}を引いたら、このキャラクターのカードプールを使います。6人全員がアンロック済みなら、現在のキャラクターを除いて対象は5人です。**シーグラスが出て、かつ指定したキャラクターが対象になる**確率は **2/9 × 1/5 = 2/45、約4.44%** です。フールをアンロック済みでほかのキャラクターを使っている場合、RT2 のシーグラスの検索でフールを指定すると、タングルグラスを探すことになります。全員をアンロックしていない場合は、実際に抽選できる人数で計算します。

## 2枠目は固定の4個から1個

{{relic:ALCHEMICAL_COFFER}}、{{relic:DRIFTWOOD}}、{{relic:RADIANT_PEARL}}、{{relic:SAND_CASTLE}}が各 **25%** です。

## 3枠目は初期レリックと固有カードが残っているかどうか

{{relic:TOUCH_OF_OROBAS}}には、以下の初期レリックのいずれかをまだ所持している必要があります。

| 初期レリック | 強化後のレリック |
| --- | --- |
| {{relic:BURNING_BLOOD}} | {{relic:BLACK_BLOOD}} |
| {{relic:RING_OF_THE_SNAKE}} | {{relic:RING_OF_THE_DRAKE}} |
| {{relic:DIVINE_RIGHT}} | {{relic:DIVINE_DESTINY}} |
| {{relic:BOUND_PHYLACTERY}} | {{relic:PHYLACTERY_UNBOUND}} |
| {{relic:CRACKED_CORE}} | {{relic:INFUSED_CORE}} |
| {{relic:SONG_BOW}} | {{relic:STORYTELLER}} |

{{relic:ARCHAIC_TOOTH}}は、対応する固有の初期カードがデッキにまだあるかを見ます。

| 初期カード | 交換後のカード |
| --- | --- |
| {{card:BASH}} | {{card:BREAK}} |
| {{card:NEUTRALIZE}} | {{card:SUPPRESS}} |
| {{card:UNLEASH}} | {{card:PROTECTOR}} |
| {{card:FALLING_STAR}} | {{card:METEOR_SHOWER}} |
| {{card:DUALCAST}} | {{card:QUADCAST}} |
| {{card:FOOLISH_SHOT}} | {{card:DIVINE_SHOT}} |

対象が両方残っているときは、2個のレリックがそれぞれ **50%** の確率で出ます。片方だけ残っていれば対応する選択肢が必ず出て、両方なくなっていれば3枠目はロックされます。たとえばフールがソングボウを失ってもフールショットを持っていれば、古代の牙が出て、そのカードをディバインショットに交換できます。

3枠目を検索するときは、オロバスに会う時点のレリックとデッキに合わせて入力してください。出現条件の前提は [[ancient]]、乱数の仕組みは [[why-predictable]] へ。
