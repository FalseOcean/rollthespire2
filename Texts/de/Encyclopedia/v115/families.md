# Familien – zusammengehörige Berechnungen bündeln

Langfristig wünsche ich mir, dass jeder Wunsch, den ein Spieler für einen Seed in Worte fassen kann, irgendwann schnell, korrekt und bequem umsetzbar ist. Dazu versuche ich, diese Wünsche in klare Bedingungen zu fassen und daraus Filter zu erzeugen, die sich sehr schnell ausführen lassen. Dafür muss ich dauerhaft am Ball bleiben, was Spielmechaniken und eure Wünsche angeht, und das Bestehende laufend pflegen, ergänzen und optimieren. Familien sind eine Möglichkeit, diese Berechnungen so zu organisieren, dass wir diesem Ziel Schritt für Schritt näher kommen.

## Ein Seed, viele verschiedene Fragen

Vielleicht willst du am Anfang ein bestimmtes Relikt, in den ersten Kämpfen bestimmte Karten, bei einem Ereignis genau das gewünschte Ergebnis und dazu eine Karte, die zu deiner Spielweise passt. Zusammengenommen ergibt das deinen Suchauftrag.

Der Filter rekonstruiert aus dem Seed die Zufallsvorgänge, die er für diese Antworten braucht. Manchmal reicht eine einzige Ziehung. Manchmal müssen mehrere Belohnungen hintereinander erzeugt werden. Anderswo geht es ums Mischen oder darum, Kandidaten der Reihe nach durchzugehen. Für die Karte müssen wir auch noch Wege erstellen und bereinigen. Rechenweg und Aufwand unterscheiden sich von Fall zu Fall.

Manche dieser Arbeiten hängen eng zusammen. Wir können ihre Voraussetzungen gemeinsam vorbereiten, eine Zufallsfolge einfach weiterlaufen lassen oder mit derselben Berechnung mehrere Ziele prüfen. Solche zusammengehörigen Beobachtungen und Berechnungen fasse ich zu einer Familie zusammen, damit sie gemeinsam verarbeitet werden.

Für die Einteilung zählen gemeinsame Voraussetzungen, verbrauchte Zufallszahlen, Rechenaufwand und die Bedeutung im Spiel. Darum entsprechen die Bereiche der Oberfläche nicht unbedingt einzelnen Familien. Was Neow anbietet, was in einer Kapsel steckt und was Transformationen aus mehreren Quellen zusammen ergeben, können etwa drei verschiedene Familien übernehmen. Laden-Relikte und andere Reliktbeutel wiederum lassen sich gemeinsam in der Reliktfamilie behandeln.

## Wo wir mit der Optimierung ansetzen

Familien geben auch der Optimierung eine einfache, klare Struktur. Für eine Familie können wir untersuchen, welche Arbeit tatsächlich anfällt, und darin Verbesserungen planen und umsetzen.

Welche Voraussetzungen lassen sich vorab klären? Welche Zufallsberechnungen wiederholen sich unnötig? Welche Kandidaten können früher ausscheiden? Wie lässt sich dieselbe Arbeit auf CPU oder GPU am besten erledigen? Für all diese Fragen haben wir nun einen konkreten Ansatzpunkt.

So ist leichter zu erkennen, welche Berechnungen wir einer Familie erspart haben und wie viel schneller sie geworden ist. Die Verbesserungen kommen auch anderen Filterkombinationen zugute, die dieselbe Berechnung nutzen. Lohnt es sich jetzt mehr, diese Familie auszuführen, kann sich das in der Reihenfolge niederschlagen und schon den nächsten Suchen helfen.

So lässt sich die Optimierung langfristig an klar umrissenen Aufgaben fortsetzen. Selbst bei komplizierten Bedingungen können wir erst einmal zur zuständigen Familie gehen und fragen, was die Berechnung wirklich braucht und wo sich weitere Arbeit lohnt.

## Bekannte Vorgaben vorab teilen, pro Seed möglichst unabhängig rechnen

Natürlich hängen die Ergebnisse verschiedener Familien miteinander zusammen. Eine Gebetsmühle vom Start verändert spätere Kampfbelohnungen. Auch das Relikt aus einer Kapsel kann weitere Berechnungen beeinflussen.

Verlangst du ausdrücklich, dass du beim Start die Gebetsmühle tatsächlich erhältst, wissen wir das schon vor Beginn der Suche. Die Familie für Kampfbelohnungen kann sich direkt auf eine Rechnung mit Gebetsmühle vorbereiten. Die Neow-Familie prüft, ob dieser Seed die Startbedingung wirklich erfüllt. Die jeweils benötigten Zufallsfolgen müssen beide trotzdem korrekt fortschreiben.

Bei der Vorbereitung der Eingaben können wir also den ganzen Auftrag berücksichtigen, während die Berechnungen pro Seed möglichst unabhängig bleiben. Jede Familie stellt aus demselben Seed und den vorbereiteten Annahmen den Zustand her, den sie selbst braucht. Zwischen normalen Familien wird vor allem weitergegeben, welche Seeds übrig sind.

Das gibt uns Spielraum bei der Reihenfolge. Wenn für die Kampfbelohnungen schon feststeht, dass die Gebetsmühle Pflicht ist, müssen sie allein für diese Information nicht bei jedem Seed auf das Ergebnis der Neow-Familie warten. Am Ende muss immer noch derselbe Seed mit ein und derselben Kombination vereinbarer Entscheidungen den gesamten Auftrag erfüllen.

## Wie genau müssen wir wissen, was in einer Kapsel steckt?

Vielleicht sagst du nur, dass du mit einer Kapsel starten möchtest. Welches Relikt darin steckt, ist dir völlig egal. Willst du anschließend nach Kampfbelohnungen filtern, müssen wir trotzdem nachsehen, was die Kapsel bei diesem Seed wirklich gibt. In der Einzelspielersuche verändert eine erhaltene Gebetsmühle die Zahl der Belohnungsgruppen auch dann, wenn sie gar nicht in den Bedingungen steht. Welche Tatsachen wir weiterverwenden müssen, hängt von den späteren Fragen ab. Siehe [[combat-rarity-relics|Seltene Karten und Relikte für Belohnungen]].

Deswegen spielt eine Familie manchmal einen früheren Spielzug nach. Schon ein einziges angenommenes Relikt kann mehrere Berechnungen verbinden. Manchmal genügt es zu wissen, wie viele Schritte eine Zufallsfolge vorrückt. Manchmal müssen wir die ganze Auswahl erzeugen, um zu wissen, mit welchem Ergebnis es weitergeht. Was du bereits ausdrücklich verlangt hast, können wir schon zur Vorbereitung dieser Berechnungen verwenden.

## Was zuerst prüfen? Aufwand und Ausschlusswirkung zählen

Mit diesen Familien können wir einen Seed in mehreren Schritten filtern. Kandidaten, die nachweislich nicht passen, scheiden möglichst früh aus. Die späteren Familien bekommen nur den Rest.

Ein besonders strenger Filter lohnt sich aber nicht unbedingt als erster. Nehmen wir an, A kostet pro Seed 1 Recheneinheit und sortiert 90 % aus. B kostet 10 Einheiten und sortiert 99 % aus. Im einfachen Fall unabhängiger Prüfungen mit annähernd konstantem Aufwand pro Seed ist es billiger, erst mit dem günstigen A die meisten Kandidaten auszusortieren und B nur den kleinen Rest zu geben.

Das lässt sich so ausdrücken.

```text
c    Rechenaufwand pro Eingabe einer Stufe
s    Anteil der verbleibenden Kandidaten
1-s  Anteil der ausgeschlossenen Kandidaten

Aufwand je ausgeschlossenen Kandidaten = c / (1-s)
```

Je kleiner der Wert, desto weniger Rechenarbeit kostet voraussichtlich der Ausschluss eines Kandidaten. Umso eher lohnt sich diese Prüfung am Anfang. Der Planner kann damit die Reihenfolge Schritt für Schritt festlegen. Komplizierte Bedingungen und konkrete Optimierungen bleiben weitgehend innerhalb der Familien.

Bei der Ausführung zählen auch die bereits bestandenen Bedingungen, der Unterschied zwischen einer vollständigen Eingabemenge und wenigen verstreuten Kandidaten sowie die Grenzen vorhandener kombinierter Verfahren. Das einfache Modell soll eine vernünftige, brauchbare Reihenfolge liefern. Es garantiert kein globales Optimum für jede Kombination abhängiger Bedingungen und jedes Gerät.

## Schätzung und Prüfung sollen der Suche helfen

Die Kostenschätzung der Familien soll vor allem dafür sorgen, dass lohnende Berechnungen an der richtigen Stelle laufen und neue Optimierungen schnell zum Einsatz kommen. Eine begründete grobe Schätzung kann genügen. Fehlt ein Kostenwert, sollte das allein keine ansonsten mögliche Suche blockieren.

Die Wahrscheinlichkeit einer Bedingung, der Anteil der Kandidaten nach einer Familie und die geschätzte Restzeit (ETA) haben unterschiedliche Aufgaben. Wie selten die ganze Kombination ist, sagt wenig darüber aus, wie viele Kandidaten eine Familie früh ausschließen kann. Für die verbleibende Wartezeit kommt es wiederum auf den gewählten Ausführungsplan an. Die ETA lässt sich weiter verbessern, dient aber vor allem zur Orientierung. Damit sie genauer wird, sollte nicht erst jede denkbare Kombination aus Bedingungen und Schaltern eine eigene Kostenrechnung brauchen.

Was die Schnellfilter der Familien übersteht, wird noch einmal anhand des gesamten Auftrags und der angegebenen Voraussetzungen beurteilt. Nur nachweislich passende Ergebnisse erhalten den Status „Bestätigt“. Unbestätigte Kandidaten behalten ihren eigenen Status. Aktivierst du den [[map-generation|verlustbehafteten Karten-Schnellfilter]], können unterwegs einige Seeds verloren gehen. Bei allen übrigen wird wie gewohnt die fertige Karte geprüft.

Familien geben uns überschaubare Einheiten, an denen wir Berechnungen und Optimierungen dauerhaft weiterentwickeln können. Auch die nötigen Abwägungen lassen sich so klar benennen. Mit jeder neuen Spielmechanik und jedem weiteren Wunsch von euch werde ich diese Familien ausbauen und verbessern, damit aus immer mehr Wünschen wirklich brauchbare Suchbedingungen werden.
