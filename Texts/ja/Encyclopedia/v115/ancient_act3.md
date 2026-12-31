# 第3層のエンシェント。全体プールと固定枠

第3層のエンシェントに欲しいレリックを2個同時に出してほしいなら、まずどのプールに入っているかを見てください。{{event:NONUPEIPE}}と{{event:TANX}}は全体プールをシャッフルして3個取り、{{event:VAKUU}}は各枠が専用のプールから1個ずつ引きます。以下はスタンダードモードでの計算です。共通の環境は [[default-environment]] へ。

## {{event:NONUPEIPE}}の基本候補9個

- {{relic:BLESSED_ANTLER}}
- {{relic:BRILLIANT_SCARF}}
- {{relic:DELICATE_FROND}}
- {{relic:DIAMOND_DIADEM}}
- {{relic:FUR_COAT}}
- {{relic:GLITTER}}
- {{relic:JEWELRY_BOX}}
- {{relic:LOOMING_FRUIT}}
- {{relic:SIGNET_RING}}

ゲームは候補プールをシャッフルして先頭の3個を取ります。各レリックが選択肢に入る確率は **3/9 = 1/3、約33.33%** です。

現在のデッキに**「迅速」をエンチャントできるカードが4枚以上**あると、{{relic:BEAUTIFUL_BRACELET}}もプールに入ります。選択肢は3個のままなので、候補10個の出現率はどれも **3/10 = 30%** です。元のレリックのどれかひとつだけが欲しい場合、条件をひとつ余分に満たすことで、かえって出現率が下がります。

## {{event:TANX}}もシャッフルして3個を取る

基本の候補9個は次のとおりです。

- {{relic:CLAWS}}
- {{relic:CROSSBOW}}
- {{relic:IRON_CLUB}}
- {{relic:MEAT_CLEAVER}}
- {{relic:SAI}}
- {{relic:SPIKED_GAUNTLETS}}
- {{relic:TANXS_WHISTLE}}
- {{relic:THROWING_AXE}}
- {{relic:WAR_HAMMER}}

出現率はそれぞれ **1/3** です。現在のデッキに**「本能」をエンチャントできるカードが3枚以上**あると、{{relic:TRI_BOOMERANG}}もプールに入り、各レリックの出現率は **3/10 = 30%** になります。

## {{event:VAKUU}}の固定3枠

| 枠 | 候補レリック | 各候補の確率 |
| --- | --- | --- |
| 1枠目 | {{relic:BLOOD_SOAKED_ROSE}}、{{relic:WHISPERING_EARRING}}、{{relic:FIDDLE}} | 1/3 |
| 2枠目 | {{relic:PRESERVED_FOG}}、{{relic:SERE_TALON}}、{{relic:DISTINGUISHED_CAPE}} | 1/3 |
| 3枠目 | {{relic:CHOICES_PARADOX}}、{{relic:MUSIC_BOX}}、{{relic:LORDS_PARASOL}}、{{relic:JEWELED_MASK}} | 1/4 |

ヴァクーは枠の順に、3つのプールから直接引きます。同時に提示されるレリックを探すなら、別々の枠から1個ずつ選んでください。同じ行にある2個のレリックはひとつの枠を取り合います。

最初の2人を検索するときは、エンシェントに会うときのデッキでエンチャントの条件を判定します。数えるのは実際にエンチャントできるカードです。目標と前提は [[ancient]]、乱数の基本は [[why-predictable]] へ。
