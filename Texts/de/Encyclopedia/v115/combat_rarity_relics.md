# Kampfbelohnungen – seltene Karten und Relikte, die Belohnungen verändern

Warum sieht man in den ersten normalen Kämpfen so selten goldene Karten? Und warum verschieben sich nach dem Erhalt der Gebetsmühle auch spätere Belohnungen? Bei jeder normalen Belohnungskarte fließt ihre Seltenheit in die Wahrscheinlichkeit für die nächste Karte ein.

## Der Seltenheitsmodifikator

| Wert | A0–A6 | A7+ |
| --- | --- | --- |
| Grundchance auf eine seltene Karte im normalen Kampf | 3 % | 1,49 % |
| Zuwachs pro nicht seltener Karte | +1 Prozentpunkt | +0,5 Prozentpunkte |
| Startwert / Reset nach einer seltenen Karte | -5 % | -5 % |
| Obergrenze | +40 % | +40 % |

Bei einer normalen Belohnungskarte würfelt das Spiel erst die Seltenheit aus und bestimmt dann die konkrete Karte. Die Chance auf eine seltene Karte ist der Grundwert plus der aktuelle Modifikator. Nehmen wir A0 direkt nach einem Reset. 3 % plus -5 % liegen noch unter null. Keine der drei Karten der ersten normalen Auswahl kann selten sein. Mit jeder nicht seltenen Karte steigt der Modifikator um 1 Prozentpunkt. Nach drei Karten beträgt die Chance für die nächste Karte also 1 %. Ist die erste Karte einer Gruppe selten, gilt der zurückgesetzte Wert schon für die beiden folgenden. Daran ändert auch das Überspringen der ganzen Gruppe nichts.

Für Bosse gilt eine eigene Regel. Gibt ein Boss Karten als Kampfbelohnung, sind sie direkt selten und setzen den Modifikator auf -5 % zurück.

## {{relic-icon:PRAYER_WHEEL}} und Dauerbonbons

Mit {{relic:PRAYER_WHEEL}} bekommst du nach einem normalen Monsterkampf eine ganze zusätzliche Gruppe aus drei Karten. Sie folgt den normalen Kampfregeln, setzt Rewards an derselben Stelle fort und liest und verändert denselben Seltenheitsmodifikator.

Wenn {{relic-icon:LASTING_CANDY}} auslöst, kommt eine Machtkarte zur Belohnung hinzu. Aus drei Karten werden vier. Im normalen Kampf gilt für die Machtkarte unmittelbar die Grundchance, also 3 % auf A0–A6 und 1,49 % ab A7+. Selbst wenn die drei normalen Karten gerade nicht selten sein können, hat die Machtkarte der Bonbons also eine Chance. Sie verbraucht Zahlen aus Rewards, lässt aber unabhängig von ihrer Seltenheit den normalen Modifikator unverändert.

{{relic:WING_CHARM}} wählt aus den passenden Belohnungskarten eine für die Verzauberung „Flott“ aus. Sobald es eine geeignete Karte gibt, greift die Wahl auf deine eigene Rewards-Folge zu. Die nächste Belohnung beginnt dann an der neuen Position.

## {{relic-icon:WHITE_BEAST_STATUE}} und die Chance auf einen Trank

In normalen Kämpfen beträgt die Chance auf einen Trank anfangs 40 %. Bekommst du im ersten Kampf keinen, steigt sie für den nächsten auf 50 %. Bekommst du einen, sinkt sie auf 30 %. Auch danach steigt die Chance bei jedem Fehlschlag und sinkt bei jedem Erfolg um jeweils 10 Prozentpunkte.

Mit {{relic:WHITE_BEAST_STATUE}} bekommst du direkt einen Trank. Die Prüfung, ob einer fällt, entfällt und die bisherige Chance bleibt erhalten. Seltenheit und Art des Tranks werden weiterhin ausgewürfelt.

## Welche Effekte berücksichtigt die RT2-Suche?

Schau zuerst, was du bei deinem Start mit Neow tatsächlich bekommen hast. Vielleicht steckt in {{relic-icon:SMALL_CAPSULE}} das Relikt {{relic:PRAYER_WHEEL}}. Vielleicht bekommst du über {{relic-icon:NEOWS_BONES}} eine {{relic-icon:LARGE_CAPSULE}} und ziehst daraus {{relic:LASTING_CANDY}}. Oder eine Kapsel enthält {{relic:WHITE_BEAST_STATUE}}.

Die Suche berücksichtigt die im Modell erfassten dauerhaften Wirkungen der Relikte, die du beim Start wirklich erhältst. Gibt dir eine Kapsel in der Einzelspielersuche zum Beispiel die Gebetsmühle, zählt ihre zusätzliche Kartengruppe auch dann mit, wenn du den Kapselinhalt offengelassen hast. Kann RT2 einen Einfluss des Starts auf die Belohnungen nicht klären, bleiben die betroffenen Ergebnisse unbestätigt. Zu Effekten, die direkt beim Erhalt auslösen, siehe [[neow-capsule]].

Verlangst du nur, dass die Gebetsmühle später in der Reliktfolge steht, betrifft das eine spätere Gelegenheit, sie zu erhalten. Für die ersten Kämpfe zählen weiterhin die Relikte, die du beim Start wirklich besitzt.

## Wann {{card:THE_HUNT}} im Kampf auslöst

Auch {{card:THE_HUNT}} bringt eine zusätzliche Auswahl aus drei Karten, wenn du damit einen Gegner tötest und den Effekt auslöst. Wie die Karten entstehen, steht fest. Ob du die Karte ziehst, ausspielst und den tödlichen Treffer landest, entscheidet sich im Kampf. Der Kampfbelohnungsfilter von RT2 rechnet damit, dass diese zusätzliche Belohnung noch nicht entstanden ist.
