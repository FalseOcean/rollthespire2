# Bosse und Aktvarianten

> Grundlage der Spielmechaniken ist Slay the Spire 2 Beta 0.115.0.

RT2 kann nach der Variante des ersten Akts, den Bossen jedes Akts und dem geordneten Bosspaar im letzten Akt auf A10 filtern. All das entsteht beim Spielstart. Du musst dafür nicht erst den Bossraum erreichen.

## Aktvarianten und bisherige Entdeckungen

| Akt | Variante |
| --- | --- |
| Erster Akt | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| Zweiter Akt | {{act:HIVE}} |
| Dritter Akt | {{act:GLORY}} |

In 0.115.0 gibt es nur im ersten Akt zufällige Varianten. Jede hat eigene Gegner, Ereignisse, Bosse und weitere Weltinhalte.

Das Spiel ermittelt zuerst die freigeschalteten Kandidaten für den ersten Akt. Ist alles freigeschaltet und sind beide Varianten entdeckt, haben {{act:OVERGROWTH}} und {{act:UNDERDOCKS}} je eine Chance von 1/2.

Im Einzelspielermodus haben freigeschaltete, aber noch unentdeckte Alternativen zum Standardakt Vorrang. Gleich nach dem Freischalten von {{act:UNDERDOCKS}} kann das Spiel diese Variante also direkt auswählen. Sobald sie als entdeckt gilt, wird wieder normal ausgelost. Ist der erste Akt in den Starteinstellungen vorgegeben, gilt diese Vorgabe.

## Die Bosse der einzelnen Varianten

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

Normalerweise wählt das Spiel pro Akt einen der drei Bosse aus dem passenden Pool, jeweils mit einer Chance von 1/3. {{encounter:WATERFALL_GIANT_BOSS}} gehört zu {{act:UNDERDOCKS}} und lässt sich nicht mit {{act:OVERGROWTH}} kombinieren.

Bosse, Ereignisse, normale Begegnungen, Elite-Gegner und weitere Inhalte teilen sich eine fortlaufende Zufallsfolge für die Welt. Wechselt die Variante, ändern sich sowohl die Pools als auch frühere Schritte der Welterstellung. RT2 bestimmt deshalb zuerst die tatsächliche Variante und spielt dann deren Welterstellung nach, um die Bosse zu ermitteln.

## Doppelboss auf A10

Im letzten Akt auf A10 wird der erste Boss wie gewohnt ausgewählt. Der zweite wird aus den beiden übrigen gezogen. Derselbe Boss kann nicht zweimal erscheinen.

Bei {{act:GLORY}} beträgt die Grundwahrscheinlichkeit für {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} beispielsweise **1/3 × 1/2 = 1/6**. Die Reihenfolge zählt. Du kannst den ersten und zweiten Boss in RT2 getrennt vorgeben und die Bossbedingungen mit der Aktvariante kombinieren.

## Wann kommt der erste starke Gegner?

In der Seed-Analyse kannst du die Reihenfolgen der normalen und der Elite-Kämpfe getrennt ansehen. Die normalen Kämpfe beginnen mit einigen schwächeren Gegnern. Bei {{act:UNDERDOCKS}} steht die erste starke Begegnung an vierter Stelle, bei {{act:HIVE}} schon an dritter. Auch ein normaler Kampf hinter einem Fragezeichen bewegt diese Reihe um eine Stelle weiter. Weichst du Kämpfen konsequent aus, siehst du die hinteren Gruppen vielleicht den ganzen Akt über nicht.
