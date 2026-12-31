# Aktionsvorhersage

Eigentlich hatte ich gar keine Vorhersagen im Durchlauf geplant. Dann wollte ich beim Spielen selbst immer mehr wissen. Und ich wollte gern die Seed-Suche, die Analyse und die Spielzüge im Durchlauf in einer einzigen Mod verbinden. Also habe ich kurzerhand selbst eine Vorhersage eingebaut.

Ich spiele mit der vollständigen Vorschau. Für den fairen Modus habe ich mich an Random Foreseer orientiert. Er soll möglichst nur Aktionen zeigen, die man durch Speichern und Laden wiederholt ausprobieren könnte.

Für Einzel- und Mehrspielermodus gibt es getrennte Einstellungen. Deine Einstellung vor dem Update gilt weiter für den Einzelspielermodus. Im Mehrspielermodus ist die Vorschau zunächst aus.

- **Aus** blendet die Vorschau auf Aktionsergebnisse aus.
- **Fair** zeigt nur Aktionen, die sich nach dem Laden im aktuellen Raum wiederholen lassen. Im Mehrspielermodus zählt, was die Gruppe nach dem Laden durch den Gastgeber erneut versuchen kann. Bei einer umstrittenen Truhe lässt sich etwa dieselbe Abstimmung wiederholen. Die Vorschau auf den nächsten Raum oder einen Trank nach dem Kampf bleibt ausgeblendet.
- **Vollständig** zeigt alle unterstützten Vorschauen. Läuft auch Random Foreseer, berücksichtigt RT2 beim automatischen Ausblenden doppelter Angaben, welche Vorschauen dort aktiv sind.

## Für welche Aktionen gibt es eine Vorschau?

Die Aktionsvorhersage liest den aktuellen Spielstand im Durchlauf. Bei mehreren Aktionen hintereinander verändert die erste Entscheidung schon den Ausgangspunkt der nächsten. Schau also nach jedem Schritt auf die neue Vorschau. Was sich schon bestätigen lässt, kann sofort erscheinen. Für spätere Effekte kommt es darauf an, ob das Modell sie abbilden kann.

Mir sind Vorhersagen am wichtigsten, die bei einer Entscheidung helfen und einigermaßen stabil sind. Bei Ergebnissen, die sich leicht verschieben und selten eine Entscheidung beeinflussen, überlege ich mir, ob sich der Aufwand lohnt. Siehe auch [[top-bar|Vorhersage in der oberen Leiste]] und [[mods|Mods]].
