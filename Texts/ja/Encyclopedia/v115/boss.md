# ボスと層のバリエーション

> 仕組みの基準は Slay the Spire 2 Beta 0.115.0

RT2 では第1層の種類、各層のボス、A10 の最終層のダブル・ボスの組み合わせを順番まで指定して検索できます。どれもゲーム開始時に生成されるので、ボス部屋に着く前からわかります。

## 層の種類と発見記録

| 位置 | 種類 |
| --- | --- |
| 第1層 | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| 第2層 | {{act:HIVE}} |
| 第3層 | {{act:GLORY}} |

0.115.0 で種類がランダムに変わるのは第1層だけです。種類ごとに敵、イベント、ボスなど、世界の内容が異なります。

ゲームはまずアンロック済みの第1層の候補を取得します。すべてアンロック済みで両方とも発見済みなら、{{act:OVERGROWTH}} と {{act:UNDERDOCKS}} はそれぞれ 1/2 の確率です。

シングルプレイでは、標準の層以外にアンロック済みでまだ発見していない層があれば、そちらが優先されます。したがって {{act:UNDERDOCKS}} をアンロックした直後は、それが直接選ばれることがあります。発見済みとして記録されると通常の抽選に戻ります。ゲーム開始時の設定で第1層が指定済みなら、その指定を使います。

## 種類ごとのボス候補プール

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

通常、各層では対応するプールのボス3体から1体を選び、確率はそれぞれ 1/3 です。{{encounter:WATERFALL_GIANT_BOSS}} は {{act:UNDERDOCKS}} に属し、{{act:OVERGROWTH}} とは組み合わせられません。

ボスの抽選は、イベントや通常の遭遇、エリートなどと、進み続ける世界生成用の乱数の状態を共有します。層の種類が変われば候補プールも、それ以前の世界生成の手順も変わります。RT2 は実際の層の種類を先に確定し、その種類の世界生成をたどってどのボスが出るかを割り出します。

## A10 のダブル・ボス

A10 の最終層では、通常どおり最初のボスを選んでから、残る2体のうち1体を次のボスに選びます。同じボスは出ません。

たとえば {{act:GLORY}} で {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} と指定したときの基本確率は **1/3 × 1/2 = 1/6** です。順番にも意味があります。RT2 では1体目と2体目のボスを個別に指定でき、層の種類とボスの条件を一緒に検索することもできます。

## 最初の強敵は何戦目？

シード分析では通常戦闘とエリートの順番を分けて見られます。通常戦闘は最初の何戦かが弱い敵です。最初の強敵は{{act:UNDERDOCKS}}では通常戦闘の4枠目、{{act:HIVE}}では3枠目です。「？」から通常戦闘が出ても1枠進みます。ずっと敵を避けて進めば、後ろのほうに並んでいる何組かには、その層で一度も会わないこともあります。
