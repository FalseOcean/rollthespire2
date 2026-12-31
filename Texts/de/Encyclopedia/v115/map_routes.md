# Kartenrouten – reicht ein Weg oder müssen alle passen?

„Ich möchte einen Weg mit 5 Elite-Kämpfen“ und „Egal wie ich gehe, ich möchte höchstens 1 Lagerfeuer und 3 Elite-Kämpfe haben“ sind zwei verschiedene Wünsche. Für den ersten genügt ein einziger Weg, für den zweiten müssen wir jeden prüfen. Gezählt wird auf vollständigen Routen vom Start bis zum Boss. Die 5 Elite-Kämpfe dürfen sich über den ganzen Weg verteilen.

## Minimum, Maximum und Vergleichsrichtung

Die **garantierte Anzahl (Guaranteed)** ist der niedrigste Wert aller vollständigen Routen, das **erreichbare Maximum (Reachable Max)** der höchste. Erst mit „mindestens“ oder „höchstens“ steht fest, ob eine Route reichen soll oder alle passen müssen.

| Bedingung | Bedeutung |
| --- | --- |
| `Garantierte Anzahl ≥ K` | Jede Route führt über mindestens K Knoten der gewählten Art |
| `Garantierte Anzahl ≤ K` | Es gibt eine Route mit höchstens K solchen Knoten |
| `Erreichbares Maximum ≥ K` | Es gibt eine Route mit mindestens K solchen Knoten |
| `Erreichbares Maximum ≤ K` | Jede Route führt über höchstens K solche Knoten |

Für einen Weg mit 5 Elite-Kämpfen setzt du das erreichbare Maximum für Elite auf mindestens 5. Soll jeder Weg höchstens 1 Lagerfeuer und 3 Elite-Kämpfe enthalten, setzt du das jeweilige erreichbare Maximum auf höchstens 1 und höchstens 3.

Im Alltagsmodus kannst du pro Akt eine Mindestzahl für eine Raumart auf der Route wählen, also für Elite-Kämpfe, Lagerfeuer oder Fragezeichen. „Summe über drei Akte“ addiert die erreichbaren Höchstwerte derselben Raumart aus allen drei Akten dieses Seeds. Diese Summe lässt sich mit Zielen für einzelne Akte kombinieren.

## Mehrere Raumarten auf demselben Weg

Vielleicht gibt es auf einer Karte eine Route mit 5 Elite-Kämpfen und eine andere mit 4 Lagerfeuern. Beide Höchstwerte passen. Ob du beides auf einem Weg schaffst, ist noch offen. Wähle dafür einen Akt und öffne „Erweitertes Zeichnen“. Die Route mit ihren Gruppen wird zum Routenziel dieses Akts. Karteneigenschaften kannst du zusätzlich filtern.

Ich möchte zum Beispiel einen Laden besuchen, zwei Elite-Gegner besiegen und danach ans Lagerfeuer. Wann ich den Laden im Verhältnis zu den Kämpfen besuche, ist mir egal. Ziehe den Laden und zwei Elite-Knoten hinein, markiere sie mit einem Rahmen als Gruppe und setze das Lagerfeuer einzeln dahinter. Erst wenn du alle drei Räume der ersten Gruppe besucht hast, zählt ein nachfolgendes Lagerfeuer für die zweite. Dazwischen dürfen normale Kämpfe, Fragezeichen und andere Räume liegen. Für die beiden Elite-Kämpfe brauchst du zwei verschiedene Knoten. Der feste normale Kampf am Anfang und das feste Lagerfeuer vor dem Boss zählen nicht für selbst eingezeichnete Knoten. Truhen bleiben bei der Reihenfolge außen vor. Bei einem Treffer kannst du im Ergebnis nachsehen, welche Route passt.

## Unvermeidliche normale Kämpfe am Anfang

Diese Eigenschaft zählt, wie viele normale Kämpfe hintereinander du zu Beginn auf jeden Fall bestreiten musst. Ein Wert von 6 bedeutet, dass die ersten sechs Räume auf jedem möglichen Anfangsweg normale Kämpfe sind. Mit der ersten anderen Raumart endet die Serie auf diesem Weg.
