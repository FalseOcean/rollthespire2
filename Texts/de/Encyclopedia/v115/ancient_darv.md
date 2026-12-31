# Darv – in welchem Akt er erscheint und welche Relikte er anbietet

Im Grundspiel 0.115.0 ist Darv der einzige Ahne im aktübergreifenden Pool. Du kannst ihn im zweiten oder dritten Akt treffen. **Die Zuteilung zu einem Akt bringt ihn nur in dessen Pool. Ob du ihm begegnest, steht damit noch nicht fest.** Die folgenden Zahlen gelten für das Grundspiel mit allen Freischaltungen, siehe [[default-environment]].

## Nach der Zuteilung wird der Ahne ausgelost

Bei der Welterstellung kümmert sich das Spiel erst um den zweiten, dann um den dritten Akt. Zuerst entscheidet es, ob Darv dem zweiten Akt zugeteilt wird. Nur falls das ausbleibt, würfelt es für den dritten. Sobald Darv zugeteilt ist, fällt er aus dem gemeinsamen Pool und kommt für spätere Akte nicht mehr infrage.

| Ergebnis | Chance auf Zuteilung | Chance auf Begegnung insgesamt |
| --- | --- | --- |
| Zweiter Akt | 1/2 | ca. 1/8 |
| Dritter Akt | 1/4 | ca. 1/16 |
| Keinem Akt zugeteilt | 1/4 | — |

Wird Darv etwa dem zweiten Akt zugeteilt, stehen dort vier Ahnen zur Wahl. Erst jetzt zieht das Spiel aus Darv, Orobas, Pael und Tezcatara den Ahnen, dem du begegnest.

## Die Reliktpools beider Akte

Sieben Relikte haben beide Akte gemeinsam.

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

{{relic:PANDORAS_BOX}} fällt weg, wenn ein Spielmodifikator das Deck des Spielers leert.

Im zweiten Akt kommen {{relic:ECTOPLASM}}, {{relic:SOZU}}, {{relic:PHILOSOPHERS_STONE}} und {{relic:VELVET_CHOKER}} hinzu. Damit sind es gewöhnlich **11 reguläre Kandidaten**. Im dritten Akt entfallen {{relic:ECTOPLASM}} und {{relic:SOZU}}. {{relic:PHILOSOPHERS_STONE}} und {{relic:VELVET_CHOKER}} bleiben, üblicherweise sind es also **9 Stück**.

## Das Mischen und die Variante mit {{relic:DUSTY_TOME}}

Das Spiel wählt zunächst aus jeder Gruppe ein Relikt und mischt dann die ausgewählten Relikte. Im Grundspiel enthält jede Gruppe nur ein Relikt. Trotzdem findet eine Zufallsziehung statt, die Darvs eigenen Zufallsgenerator für Ereignisse weiterschaltet. Eine Vorhersage muss auch diese Aufrufe berücksichtigen.

Danach sind zwei Ergebnisse gleich wahrscheinlich. Entweder **bleiben die ersten drei Relikte liegen** oder **nur die ersten beiden bleiben und {{relic:DUSTY_TOME}} kommt auf den dritten Platz**. {{relic:DUSTY_TOME}} wird beim normalen Mischen ausgelassen und hat damit direkt eine Chance von **1/2**. Daneben können zwei bestimmte reguläre Relikte im Angebot stehen. Für ein drittes bleibt kein Platz.

Bei n zulässigen regulären Relikten ergibt sich die Chance für ein bestimmtes Relikt aus dem Mittelwert beider Varianten, also **(3/n + 2/n) ÷ 2 = 5/(2n)**. Das sind im zweiten Akt normalerweise rund **22,7 %**, im dritten rund **27,8 %**. Fallen Kandidaten wie {{relic:PANDORAS_BOX}} weg, musst du neu rechnen.

## Wie weit kann RT2 das prüfen?

Du kannst den Akt für Darv festlegen und ein bestimmtes Relikt oder mehrere Relikte im selben Angebot verlangen. Kommt {{relic:DUSTY_TOME}} ins Angebot, bestimmt das Spiel den Inhalt mit dem Belohnungs-Zufallsgenerator (Rewards RNG) des jeweiligen Spielers und dem Pool zulässiger Ahnenkarten. **Ein Filter auf das Angebot dieses Relikts prüft noch keine der enthaltenen Karten.** Zum Zufallsprinzip siehe [[why-predictable]], zur Unterscheidung zwischen Ahne, Voraussetzungen und Angebot siehe [[ancient]].

Bei der Wahl von {{relic:ASTROLABE}} oder {{relic:PANDORAS_BOX}} kannst du auch die Ergebnisse der Transformation vorgeben. Wie sich Zielkarten, Anzahl und frühere Transformationen auswirken, erfährst du unter [[transform|Kombinationen von Transformationen]].
