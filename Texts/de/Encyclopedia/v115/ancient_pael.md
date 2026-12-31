# Pael – drei Pools und ungleiche Gewichte

Pael bietet dir auf jedem der drei Plätze ein Relikt an. Der erste hat einen festen Pool. Beim zweiten spielen dein Deck und die Gewichtung der Relikte mit hinein. Der dritte hängt davon ab, ob du schon einen Begleiter aus einem Ereignis hast. Die Pools und Wahrscheinlichkeiten gelten für das Grundspiel 0.115.0, siehe [[default-environment]].

## Erster Platz – immer eines von drei Relikten

{{relic:PAELS_FLESH}}, {{relic:PAELS_HORN}} und {{relic:PAELS_TEARS}} sind immer dabei, mit je **1/3**.

## Zweiter Platz – Voraussetzungen und Gewichtung

{{relic:PAELS_WING}} und {{relic:PAELS_GROWTH}} sind immer dabei. Für die anderen beiden gelten folgende Bedingungen.

- {{relic:PAELS_CLAW}} erfordert mindestens **3 Karten vom Typ „Verteidigen“, die sich mit „Klebrig“ verzaubern lassen**. Die Kennzeichnung als „Verteidigen“ allein reicht nicht aus. Auch die Regeln der Verzauberung müssen es zulassen.
- {{relic:PAELS_TOOTH}} erfordert mindestens **5 Karten im aktuellen Deck, die du auf normalem Weg entfernen kannst**.

{{relic:PAELS_WING}} sowie, sofern verfügbar, {{relic:PAELS_CLAW}} und {{relic:PAELS_TOOTH}} haben jeweils **Gewicht 2**, {{relic:PAELS_GROWTH}} nur **Gewicht 1**. Deshalb sind die vier Relikte unterschiedlich wahrscheinlich.

| Verfügbarkeit der beiden bedingten Relikte | {{relic:PAELS_WING}} | {{relic:PAELS_CLAW}} | {{relic:PAELS_TOOTH}} | {{relic:PAELS_GROWTH}} |
| --- | --- | --- | --- | --- |
| Keines | 2/3 | 0 | 0 | 1/3 |
| Nur {{relic:PAELS_CLAW}} | 2/5 | 2/5 | 0 | 1/5 |
| Nur {{relic:PAELS_TOOTH}} | 2/5 | 0 | 2/5 | 1/5 |
| Beide | 2/7 | 2/7 | 2/7 | 1/7 |

Selbst wenn du nur {{relic:PAELS_WING}} suchst, gib die tatsächlichen Voraussetzungen für die anderen beiden an. Sind beide im Pool, sinkt die Chance auf {{relic:PAELS_WING}} von **2/3** auf **2/7**.

## Dritter Platz – hast du einen Begleiter aus einem Ereignis?

Ohne einen solchen Begleiter haben {{relic:PAELS_EYE}}, {{relic:PAELS_BLOOD}} und {{relic:PAELS_LEGION}} jeweils eine Chance von **1/3**. Hast du bereits einen, fällt {{relic:PAELS_LEGION}} weg. {{relic:PAELS_EYE}} und {{relic:PAELS_BLOOD}} kommen dann auf je **1/2**.

Im Überwuchs im ersten Akt kannst du beim Ereignis {{event:BYRDONIS_NEST}} die Karte {{card:BYRDONIS_EGG}} erhalten. **Schon das Ei im Deck zählt als Begleiter aus einem Ereignis, auch vor dem Schlüpfen.** Damit fällt {{relic:PAELS_LEGION}} bei Pael bereits weg. Brütest du das Ei am Lagerfeuer aus, zählt auch das daraus gewonnene Relikt {{relic:BYRDPIP}} als Begleiter. Die Bedingung bleibt also erfüllt.

## Was du hier angibst

Dein Suchziel in RT2 sind die Relikte, die du angeboten bekommen möchtest. Ob {{relic:PAELS_CLAW}}, {{relic:PAELS_TOOTH}} und {{relic:PAELS_LEGION}} infrage kommen, hängt von deinem Zustand bei der Ankunft bei Pael ab. Mit dem Häkchen bei „Verfügbar“ legst du fest, was in den Pool kommt. Das Relikt muss dann nicht gezogen werden. Auch wenn du gar nicht nach {{relic:PAELS_LEGION}} suchst, musst du das Ei berücksichtigen. Den Unterschied zwischen Ziel und Voraussetzung erklärt [[ancient]], das Zufallsprinzip [[why-predictable]].
