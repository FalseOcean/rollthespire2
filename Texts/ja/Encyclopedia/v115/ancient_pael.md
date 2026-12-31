# パエルの3つの候補プールと異なる重み

パエルは3つの枠にレリックを1個ずつ提示します。1枠目は固定プールからの抽選、2枠目はデッキに左右される重み付き抽選、3枠目はすでにイベントのペットがいるかどうかで変わります。以下のプールと確率はバニラの 0.115.0 に基づきます。環境の説明は [[default-environment]] へ。

## 1枠目は固定の3個から1個

{{relic:PAELS_FLESH}}、{{relic:PAELS_HORN}}、{{relic:PAELS_TEARS}}は常に候補に入り、それぞれ **1/3** です。

## 2枠目の出現条件と重み

{{relic:PAELS_WING}}と{{relic:PAELS_GROWTH}}は常に候補に入ります。残りの2個が出るには、次の条件を満たす必要があります。

- {{relic:PAELS_CLAW}}　現在のデッキに**「べとべと」をエンチャントできる防御カードが3枚以上**あること。防御のタグだけでは足りず、エンチャントのルールにも合う必要があります。
- {{relic:PAELS_TOOTH}}　現在のデッキに**通常の方法で削除できるカードが5枚以上**あること。

{{relic:PAELS_WING}}と条件を満たした{{relic:PAELS_CLAW}}、{{relic:PAELS_TOOTH}}はそれぞれ**重みが2**、{{relic:PAELS_GROWTH}}だけは**重みが1**です。したがって4個を同じ確率で引くわけではありません。

| 条件付きレリック2個の出現可否 | {{relic:PAELS_WING}} | {{relic:PAELS_CLAW}} | {{relic:PAELS_TOOTH}} | {{relic:PAELS_GROWTH}} |
| --- | --- | --- | --- | --- |
| 両方不可 | 2/3 | 0 | 0 | 1/3 |
| {{relic:PAELS_CLAW}}のみ可 | 2/5 | 2/5 | 0 | 1/5 |
| {{relic:PAELS_TOOTH}}のみ可 | 2/5 | 0 | 2/5 | 1/5 |
| 両方可 | 2/7 | 2/7 | 2/7 | 1/7 |

{{relic:PAELS_WING}}だけを探す場合も、ほかの2個の条件を実際の状態に合わせて入力してください。両方が候補プールに入ると、{{relic:PAELS_WING}}の確率は **2/3** から **2/7** に変わります。

## 3枠目はイベントのペットがいるかどうか

イベントのペットがいないときは{{relic:PAELS_EYE}}、{{relic:PAELS_BLOOD}}、{{relic:PAELS_LEGION}}が各 **1/3** です。すでにいるときは{{relic:PAELS_LEGION}}が外れ、{{relic:PAELS_EYE}}と{{relic:PAELS_BLOOD}}が各 **1/2** です。

第1層の繁茂の地の{{event:BYRDONIS_NEST}}では{{card:BYRDONIS_EGG}}をもらえます。**卵がデッキにあるだけでイベントのペットに数えられ、ふ化させる必要はありません**。したがってパエルに会うときには、もう{{relic:PAELS_LEGION}}は出ません。休憩所でふ化させて手に入る{{relic:BYRDPIP}}もイベントのペットなので、この状態は続きます。

## 入力するのはその時点の前提

RT2 の目標は、どのレリックを提示してほしいかです。{{relic:PAELS_CLAW}}、{{relic:PAELS_TOOTH}}、{{relic:PAELS_LEGION}}の出現条件は、パエルに会うときの前提です。「可」にチェックを入れると、実際の候補プールが決まります。そのレリックを必ず引くよう求めるわけではありません。{{relic:PAELS_LEGION}}を検索しない場合も、卵の所持をこの前提に反映する必要があります。目標と前提の違いは [[ancient]]、乱数の基本は [[why-predictable]] へ。
