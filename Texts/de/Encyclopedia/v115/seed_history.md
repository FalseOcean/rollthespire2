# Seeds – wonach suchen wir eigentlich?

Wenn wir von einem „Seed“ sprechen, sehen wir meistens so etwas vor uns.

> [[seed:001W48N6QUWB]]

Eine Zeichenfolge eben.

Da liegt folgender Gedanke nahe.

> Eine andere Zeichenfolge bedeutet einen anderen Durchlauf.
> Wenn ich immer neue Zeichenfolgen ausprobiere, bekomme ich auch immer mehr verschiedene Ergebnisse.

Sobald man aber selbst einen Seedfilter baut, stellt man fest, dass die Sache ein bisschen merkwürdiger ist.

## Wie groß ist ein Seed eigentlich?

STS2 erzeugt standardmäßig Seeds mit **12 Zeichen**. Natürliche Seeds in RT2 folgen denselben Regeln.

Für jede Stelle stehen **34 verschiedene Zeichen** zur Wahl. Beim Abschreiben verwechselt man leicht Zeichen wie

> `O` und `0` oder `I` und `1`.

Deshalb wandelt das Spiel die Eingabe in Großbuchstaben um, ersetzt `O` durch `0` und `I` durch `1` und entfernt Leerraum am Anfang und am Ende.

Allerdings **akzeptiert das Spiel mehr Eingabeformate, als es selbst standardmäßig erzeugt**. Für einen eigenen Seed kannst du auch kürzere oder längere Texte eingeben. Es müssen keine 12 Zeichen sein.

Allein für diese 12 Stellen gibt es

> **34¹² ≈ 2,386 × 10¹⁸**

oder, grob gerundet,

> **2,38 Trillionen Zeichenfolgen.**

Das ist schon enorm. Gezählt haben wir damit die möglichen Kombinationen dieses Formats. Bei der automatischen Erzeugung filtert das Spiel noch ungeeignete Wörter heraus.

Nun verwendet das Spiel diese 12 Zeichen aber nicht direkt für jedes einzelne Zufallsergebnis.

Dazwischen liegt noch ein Schritt.

## Hinter dem Seed steckt ein Hashwert

Das Spiel berechnet aus dem vereinheitlichten Seedtext mit einer Hashfunktion eine interne Zahl.

Bei normalen Seeds liefert xxHash64 einen internen Ausgangswert mit **64 Bit**.

Damit gibt es für diesen internen Ausgangswert

> **2⁶⁴ ≈ 1,845 × 10¹⁹**

mögliche Werte.

Hier wird es interessant.

> **Es gibt mehr mögliche 64-Bit-Ausgangswerte als Standard-Seeds mit 12 Zeichen.**

`34¹²` sind nur etwa **12,94 %** von `2⁶⁴`. Selbst wenn jede Standardzeichenfolge einen anderen Ausgangswert ergäbe, könnten wir höchstens diesen Anteil abdecken. Bei Hashkollisionen wäre die tatsächliche Abdeckung noch kleiner.

Es kann also nicht zu jedem möglichen 64-Bit-Ausgangswert einen passenden Standard-Seed mit 12 Zeichen geben.

Oder anders ausgedrückt,

> **im Spiel gibt es ein ganzes „Universum möglicher Zufallsstartpunkte“, größer als der Raum der Standard-Seedtexte. Mit dem Standardformat gelangen wir nur in einen Teil davon.**

Das heißt nicht, dass uns auch mit allen anderen zulässigen Texteingaben nur diese 12,94 % offenstehen. Aber schon der Größenvergleich zeigt, dass es für viele Ausgangswerte keinen passenden Standard-Seed mit 12 Zeichen gibt.

RT2 kann aus dem Seed-Text den Ausgangswert berechnen oder erst einen passenden Ausgangswert suchen und dann eine Eingabe dafür finden.

Ich möchte etwa bei Neow „Neues Blatt“ nehmen und „Feuer schüren“ erhalten. Ich könnte jeden Seed ausprobieren. Oder ich beginne mit Durchläufen, deren erste Umwandlung „Feuer schüren“ ergibt, und prüfe dann, ob Neow „Neues Blatt“ anbietet und alle weiteren Bedingungen erfüllt sind.

Für natürliche Seeds muss es eine 12-stellige Schreibweise geben, die das Spiel zufällig erzeugen kann. Im Profi-Modus lassen [[searching|erweiterte Seeds]] längere Eingaben zu. So werden weitere Durchläufe spielbar.

Verschiedene Texte können trotzdem denselben Hashwert ergeben. Bei gleicher Version, denselben Einstellungen und denselben relevanten Spielzügen können sie daher vom gleichen Zufallsstartpunkt aus zu denselben Ergebnissen führen. Mehr zum Zusammenhang zwischen Zufallsstand und Aktionen unter [[why-predictable]].

## Was tut ein Filter eigentlich?

Ich stelle mir den ganzen Raum möglicher Seedtexte gern als Sternenhimmel vor.

Jeder Seed, den wir eingeben können, ist ein Stern. Manche Sterne haben verschiedene Namen und führen vielleicht doch zum selben Ausgangspunkt.

Meistens wollen wir gar nicht wissen,

> „Was gibt es auf diesem Planeten alles?“

Wir haben einfach einen Wunsch.

> „Such mir an diesem Himmel Sterne mit einer bestimmten Eigenschaft.“

Das ist die Aufgabe des **Filters**.

Zum Beispiel so.

> Am Anfang muss ich ein bestimmtes Relikt von Neow bekommen.
> In {{relic:NEOWS_BONES}} müssen zwei ganz bestimmte Relikte stecken.
> {{relic:LEAFY_POULTICE}} muss mir durch Transformation bestimmte Karten geben.
> Im ersten Akt muss ein bestimmter Boss warten.

Der Filter nimmt einen Seed nach dem anderen, stellt genau den Teil des Zufallszustands wieder her, den diese Bedingung braucht, und fragt,

> **passt er?**

Steht fest, dass er nicht passt, geht es sofort zum nächsten. Was sich noch nicht entscheiden lässt, bleibt für die spätere Prüfung übrig.

Deshalb lassen sich manche Bedingungen, die furchtbar kompliziert aussehen, in Wirklichkeit sehr schnell filtern.

Nehmen wir einmal

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → bestimmte Karten durch Transformation

Aus Spielersicht ist das schon eine ganze Kette von Bedingungen.

Aber all das passiert sehr früh. Wir müssen nur einen kurzen Abschnitt der bisherigen Zufallsvorgänge rekonstruieren. Die konkreten Optionen und Voraussetzungen für Transformationen erklären [[neow-offer]] und [[neow-transform]].

Der Rechner weiß schon, ob wir diesen Stern suchen, bevor er überhaupt richtig darauf „gelandet“ ist.

## Die Vorhersage hat eine andere Aufgabe

Bei der Vorhersage steht eines schon fest.

> **Wir haben uns auf einen Seed festgelegt.**

Die Frage lautet jetzt nicht mehr

> „Passt er?“

Jetzt fragen wir uns,

> „Was steckt denn alles in diesem Seed?“

Wenn der Filter am Sternenhimmel nach Sternen sucht, ist die Vorhersage eher so, als würden wir

> **wirklich auf diesem Stern landen und ihn erkunden.**

Gleich nach der Landung erkennen wir vieles auf den ersten Blick.

Zum Beispiel,

> was Neow anbietet,
> wer die Bosse sind,
> wie die Reliktbeutel anfangs sortiert sind,
> wie die Karte aussieht.

Das steht beim Start weitgehend fest. Für die Vorhersage müssen wir kaum in die Tiefe gehen.

Fragen wir aber weiter,

> **„Welche goldenen Karten bekomme ich nach dem Boss des ersten Akts angeboten?“**

sieht die Sache schon ganz anders aus.

Für diese Belohnung reicht die einfache Rechnung

> Seed + Boss

nicht aus.

Bis zum Boss hast du vielleicht schon viele Kampfbelohnungen gesehen. Diese bewegen die zugehörige Rewards-Folge laufend weiter. Für die regulären goldenen Karten des Bosses steht die Seltenheit fest. Den bei normalen Belohnungen angesammelten Seltenheitsmodifikator können wir hier nicht einfach anwenden. Welche goldene Karte es im Einzelnen wird, hängt aber weiterhin von den zuvor verbrauchten Zufallszahlen ab.

Welchen Weg du nimmst, wie viele Kämpfe du bestreitest, ob du unterwegs zusätzliche Belohnungen auslöst, ob du ein Relikt bekommst, das Belohnungen verändert …

All das kann sich auf die Karten nach dem Boss auswirken. Die Voraussetzungen für Belohnungen findest du unter [[combat]].

Für diese Antwort kann die Vorhersage also nicht einfach „kurz ans Ende des ersten Akts springen und nachsehen“.

Sie muss wissen,

> **wie du dorthin gekommen bist.**

### Je tiefer die Vorhersage geht, desto teurer wird die Vorgeschichte

Wie schwer ein Ergebnis vorherzusagen ist, hängt also nur zum Teil davon ab,

> wie weit es vom Start entfernt liegt.

Wichtiger ist die Frage,

> **wie viel vom bisherigen Spielverlauf wir für dieses Ergebnis kennen müssen.**

Ein sehr spätes Ergebnis mit einem eigenen Zufallsgenerator lässt sich vielleicht ganz leicht vorhersagen.

Umgekehrt kann schon eine Belohnung im ersten Akt schwer vorauszusehen sein, wenn sie vom gesamten bis dahin angesammelten Zustand abhängt.

In der [[analysis|Seed-Analyse]] kannst du dir zuerst ansehen, was schon bekannt ist. Im Einzelspieler-Durchlauf lässt sich dann vom aktuellen Zustand aus berechnen, was du in diesem Akt auf deiner [[path-prediction|eingezeichneten Route]] mit deinen gewählten Aktionen bekommen kannst. Was du noch nicht entschieden hast, bleibt dir überlassen.

## Findet der Filter denn garantiert alles?

Ich möchte dir möglichst schnell einen Seed finden, den du wirklich spielen willst. Jede Suche betrachtet zunächst einen Bereich. Günstige Prüfungen schließen offensichtlich ungeeignete Kandidaten aus, die übrigen Seeds werden genauer geprüft. „Bestätigt“ heißt, dass ein Ergebnis die abschließende Modellprüfung für diese Suche bestanden hat. Reichen die Informationen nicht aus oder überspringst du die Prüfung bewusst, steht beim Ergebnis „Unbestätigt“.

Ein Beispiel, bei dem du selbst abwägen kannst. Für eine Suche nach Karten kannst du den „Verlustbehafteten Karten-Schnellfilter“ einschalten. Er prüft schon einen Zwischenstand der Karte. Dabei können Seeds früh ausscheiden, deren fertige Karte eigentlich passen würde. Willst du diese Chancen behalten, lass den Filter ausgeschaltet. Dann prüft die Suche die vollständige Karte. Siehe [[map-generation|Kartenerstellung]].

Wenn du mehrere sehr seltene Bedingungen kombinierst und die Suche keinen Treffer liefert, schau zuerst, wie groß der durchsuchte Bereich war und welche Voraussetzungen dein Ziel hat. Zu beweisen, dass am ganzen Himmel kein einziger solcher Stern steht, wäre eine andere Aufgabe. Siehe [[reading-guide]] und [[faq]].

## Warum unterstütze ich 0.107 nicht mehr?

Das hat technische Gründe und hängt auch mit der Größe des Seedraums selbst zusammen.

In den von mir geprüften Versionen 0.107.1 und 0.108.0 lief der Seed letztlich auf einen **32-Bit-Ausgangswert** hinaus.

Die theoretische Obergrenze lag damit bei nur

> **2³² ≈ 4,29 Milliarden**

Seit 0.109.0 verwenden normale Seeds einen 64-Bit-Hashwert.

Ausgehend von

> 4,29 Milliarden

ist die Menge der möglichen internen Ausgangswerte damit um ein Vielfaches gewachsen.

Zum normalen Spielen sind 4,29 Milliarden schon sehr viel.

Für einen Seedfilter wie RT2, bei dem immer neue Bedingungen hinzukommen, wird es darin aber schnell eng.

Stell dir vor, eine bestimmte Kombination tritt im Schnitt

> einmal unter zehn Millionen verschiedenen Ausgangspunkten auf.

Kommen dann noch weitere seltene Wünsche dazu, bleiben vielleicht nur wenige Chancen. Die Bedingungen sind nicht unbedingt unabhängig voneinander, wir dürfen die Wahrscheinlichkeiten also nicht einfach multiplizieren. Aber in einem alten Suchraum mit höchstens rund 4,29 Milliarden Ausgangswerten ist es durchaus vorstellbar, dass

> **im gesamten Raum kein einziger Treffer existiert.**

Auch längere Seedtexte können diese Obergrenze nicht sprengen. Neuere Versionen lassen uns mehr Möglichkeiten erkunden. Dass es für jede beliebige Kombination eine Lösung gibt, können sie ebenso wenig garantieren.

Gleichzeitig gibt es in RT2 inzwischen einiges zu pflegen.

> GPU-Suche
> Komplexere Vorhersagen für Neow und Relikte
> Mehrspielermodus
> Karten
> Kompatibilität mit Mod-Umgebungen
> Immer mehr Bedingungen, die mehrere Spielmechaniken miteinander verbinden

All das nach 0.107 zurückzuübertragen und vollständig kompatibel zu machen, wäre schwierig. Mit dem Austausch einer Hashfunktion wäre es längst nicht getan.

Für die alte Version müssten wir die Schnittstellen des Spiels, die Pools, den Verbrauch von Zufallszahlen und die Spielmechaniken erneut prüfen, anpassen und dauerhaft pflegen.

So viel Aufwand für Kompatibilität und Pflege bei einem deutlich kleineren Seedraum, in dem es für extreme Kombinationen vielleicht gar keine Lösung gibt?

> **Ich finde, das lohnt sich kaum noch.**

Deshalb konzentriere ich mich bei RT2 heute auf die späteren Versionen.

Das heißt nicht, dass die Seeds aus 0.107 wertlos wären.

Aber RT2 entwickelt sich immer stärker zu einem Werkzeug mit dem Ziel,

> **euch bei der Suche nach ausgesprochen ungewöhnlichen und ganz bestimmten Seeds zu helfen.**

Und dafür ist der größere Seedraum neuerer Versionen schon für sich genommen sehr wichtig.
