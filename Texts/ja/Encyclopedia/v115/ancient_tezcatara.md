# テスカタラのレリック3枠

テスカタラは3つの候補プールからレリックを1個ずつ提示します。デッキの前提があるのは最初のプールだけです。以下のルールはバニラの 0.115.0 に基づきます。共通の環境は [[default-environment]] へ。

## 1枠目はベーシックのストライクが残っているかどうか

固定の候補は{{relic:VERY_HOT_COCOA}}と{{relic:YUMMY_COOKIE}}です。現在のデッキに**ベーシックのストライク系カード**が残っていれば、{{relic:NUTRITIOUS_SOUP}}も加わり、3個が各 **1/3** になります。

ベーシックのストライクをすべて削除または変化させていると、{{relic:NUTRITIOUS_SOUP}}は加わらず、{{relic:VERY_HOT_COCOA}}と{{relic:YUMMY_COOKIE}}が各 **1/2** になります。出現条件は{{relic:NUTRITIOUS_SOUP}}自体に加え、プール全体の確率を変えます。

## 2枠目と3枠目

2枠目は固定で{{relic:BIIIG_HUG}}、{{relic:STORYBOOK}}、{{relic:TOASTY_MITTENS}}のうち1個を取り、それぞれ **1/3** です。

3枠目は固定で{{relic:GOLDEN_COMPASS}}、{{relic:PUMPKIN_CANDLE}}、{{relic:TOY_BOX}}、{{relic:SEAL_OF_GOLD}}のうち1個を取り、それぞれ **1/4** です。どちらのプールにも追加の出現条件はありません。

## 検索の前提

RT2 はテスカタラに会ったときにベーシックのストライクがまだあるかどうかで最初のプールを作り、3回の選択肢の抽選を再現します。{{relic:SEA_GLASS}}のような対象キャラクターの分岐はありません。ただし同じ枠には1個しか出ないので、その枠の複数の候補を同時に出すよう要求することはできません。出現条件と目標については [[ancient]]、乱数の基本は [[why-predictable]] へ。
