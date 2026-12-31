# Przewidywanie skutków działań

Początkowo wcale nie planowałem prognoz w trakcie wyprawy. Później podczas gry chciałem sprawdzać coraz więcej rzeczy. Zależało mi też na tym, żeby połączyć wyszukiwanie ziaren, analizę i działania w grze w jednym modzie, więc w końcu sam zrobiłem takie narzędzie.

Sam włączam tryb pełny. Przy tworzeniu trybu uczciwego wzorowałem się na Random Foreseer. Starałem się ograniczyć zakres do działań, które można wielokrotnie wypróbować, zapisując i wczytując grę.

Grę jednoosobową i wieloosobową możesz skonfigurować osobno. Dotychczasowe ustawienia sprzed aktualizacji zostają w grze jednoosobowej. W wieloosobowej prognozy są domyślnie wyłączone.

- **Wyłączony** ukrywa podgląd skutków działań.
- **Uczciwy** pokazuje tylko działania, które po wczytaniu zapisu da się powtórzyć w bieżącym pomieszczeniu. W grze wieloosobowej liczy się to, co może powtórzyć drużyna po wczytaniu zapisu przez gospodarza. Na przykład rywalizację o łupy ze skrzyni można powtórzyć przy takim samym głosowaniu. Prognozy następnego pomieszczenia, mikstury po walce i podobne informacje są ukryte.
- **Pełny** pokazuje wszystkie obsługiwane podglądy. Gdy korzystasz też z Random Foreseer, przy automatycznym usuwaniu powtórzeń RT2 sprawdza również, które funkcje są włączone w drugim modzie.

## Dla których działań zobaczysz wynik?

Prognozy odczytują bieżący stan gry. Przy kolejnych działaniach wcześniejszy wybór zmienia punkt wyjścia następnego, więc trzeba spojrzeć jeszcze raz po zmianie stanu. To, co da się potwierdzić, możemy pokazać od razu. Dalsze skutki zależą od tego, czy model potrafi je uwzględnić.

Priorytet daję względnie stabilnym wynikom, które pomagają podjąć decyzję. Jeśli coś bardzo łatwo zakłócić, a rzadko wpływa to na wybór, zastanawiam się, czy warto poświęcać tyle pracy na przewidywanie. Więcej w artykułach [[top-bar|Prognozy na górnym pasku]] i [[mods|Mody]].
