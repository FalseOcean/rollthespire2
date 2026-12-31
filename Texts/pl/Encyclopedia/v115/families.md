# Rodziny — jak łączymy powiązane obliczenia

Moim długofalowym celem jest to, żeby każde wymaganie dotyczące ziarna, jakie gracz potrafi opisać, doczekało się w końcu wydajnego, poprawnego i wygodnego w użyciu rozwiązania. Staram się więc przekładać te życzenia na jasno określone warunki, a następnie kompilować je do postaci obliczeń pozwalających szybko filtrować ziarna. Wymaga to stałego śledzenia mechanik gry i potrzeb graczy, ciągłego utrzymywania, uzupełniania i optymalizowania programu. Rodziny to jeden ze sposobów, w jaki porządkujemy obliczenia i krok po kroku zbliżamy się do tego celu.

## Jedno ziarno, wiele różnych pytań

Gracz może chcieć zdobyć konkretny artefakt na początku, zobaczyć upatrzone karty w pierwszych kilku walkach, uzyskać określony wynik wydarzenia i do tego wszystkiego dostać mapę pasującą do swojego stylu gry. Razem te wymagania tworzą jedno zapytanie o ziarno.

Wyszukiwarka na podstawie ziarna odtwarza losowania potrzebne do odpowiedzi na te pytania. Czasem wystarczy jedno losowanie. Innym razem trzeba utworzyć kilka kolejnych nagród, potasować pulę, przejrzeć kandydatów, a w przypadku mapy jeszcze utworzyć i uporządkować trasy. Obliczenia przebiegają różnie i mają różny koszt.

Niektóre zadania są przy tym ściśle powiązane. Można wspólnie przygotować założenia, kontynuować losowania od osiągniętego stanu, a jednym obliczeniem sprawdzić kilka celów. Takie powiązane obserwacje i obliczenia grupuję w jedną rodzinę, żeby przetwarzać je razem.

Przy podziale na rodziny biorę pod uwagę wspólne założenia, zużycie liczb losowych, koszt obliczeń i znaczenie poszczególnych działań w samej grze. Dlatego podział interfejsu nie musi odpowiadać podziałowi na rodziny. Przykładowo oferta Neow, zawartość kapsuły i łączny wynik zmian kart z kilku źródeł mogą należeć do osobnych rodzin. Z kolei artefakty handlarza można rozpatrywać razem z pozostałymi workami w rodzinie artefaktów.

## Konkretne miejsce na optymalizację

Rodziny dają też prosty i przejrzysty sposób organizacji pracy nad wydajnością. Możemy przeanalizować zadania jednej rodziny, a potem w jej obrębie zaplanować i wdrożyć ulepszenia.

Które założenia można przygotować z góry? Których obliczeń związanych z losowaniem nie trzeba powtarzać? Których kandydatów da się odrzucić wcześniej? Jak najlepiej wykonać ten sam fragment pracy na CPU lub GPU? Wiadomo już, gdzie szukać odpowiedzi na te pytania.

Łatwiej wtedy zobaczyć, których obliczeń udało się rodzinie uniknąć i o ile przyspieszyła. Z usprawnienia mogą też skorzystać różne kombinacje filtrów używające tego samego fragmentu obliczeń. Kiedy dana rodzina staje się bardziej opłacalna, można uwzględnić jej nową przewagę w kolejności wykonywania i wykorzystać ją w następnych wyszukiwaniach.

Dzięki temu możemy przez długi czas stopniowo usprawniać konkretne, jasno wydzielone zadania. Nawet przy skomplikowanym warunku zawsze można zacząć od jego rodziny i przeanalizować, czego naprawdę wymaga dane obliczenie i co jeszcze warto poprawić.

## Znane wymagania udostępniamy z góry, a każde ziarno sprawdzamy możliwie niezależnie

Oczywiście wyniki różnych rodzin mogą na siebie wpływać. Zdobycie Młynka modlitewnego na początku zmieni późniejsze nagrody za walkę. Artefakt z kapsuły też może wpłynąć na dalsze obliczenia.

Jeśli gracz wprost wymaga faktycznego zdobycia Młynka modlitewnego na początku, znamy to założenie jeszcze przed rozpoczęciem wyszukiwania. Rodzina nagród za walkę może od razu przygotować obliczenia dla gracza z młynkiem, a rodzina Neow sprawdzi, czy na danym ziarnie początek wyprawy rzeczywiście spełnia wymaganie. Każda z nich nadal musi poprawnie uwzględnić potrzebne losowania.

W ten sposób podczas przygotowywania danych wejściowych można uwzględnić całe zapytanie, a przy sprawdzaniu kolejnych ziaren zachować możliwie dużą niezależność obliczeń. Każda rodzina na podstawie tego samego ziarna i przygotowanych założeń odtwarza stan, którego sama potrzebuje. Między zwykłymi rodzinami przekazujemy głównie informację o tym, które ziarna pozostały.

Daje nam to też swobodę ustalania kolejności wykonywania. Skoro obliczenia nagród za walkę już znają warunek „trzeba zdobyć Młynek modlitewny”, nie muszą czekać na sprawdzenie każdego ziarna przez rodzinę Neow tylko po to, by uzyskać tę informację. Ostatecznie całe zapytanie nadal musi być spełnione na jednym ziarnie przy jednym spójnym zestawie wyborów.

## Co jest w kapsule i jak daleko trzeba to policzyć?

Możesz też powiedzieć tylko, że na początku weźmiesz kapsułę, bez wskazywania, jaki artefakt ma być w środku. Żeby potem szukać nagród za walkę, musimy sprawdzić, co kapsuła faktycznie daje na tym ziarnie. W wyszukiwaniu jednoosobowym nawet jeśli nie wpiszesz Młynka modlitewnego w warunkach, jego faktyczne zdobycie zmieni liczbę grup nagród. To, które ustalone fakty trzeba wykorzystać dalej, zależy od pytań w kolejnych warunkach. Zobacz [[combat-rarity-relics|Rzadkie karty i artefakty zmieniające nagrody]].

Dlatego rodzina czasami odtwarza wcześniejszy fragment działań. Jeden jasno określony odbiór nagrody może połączyć kilka fragmentów obliczeń. Czasem wystarczy wiedzieć, o ile kroków przesunął się strumień losowań. Kiedy indziej trzeba utworzyć całą grupę opcji, żeby wiedzieć, który wynik wykorzystać dalej. Warunki podane przez ciebie wprost możemy od razu wykorzystać do przygotowania tych obliczeń.

## Co sprawdzić najpierw? Liczy się koszt i skuteczność odrzucania

Dzięki rodzinom możemy sprawdzać ziarno etapami. Kandydaci, o których już wiadomo, że nie spełniają wymagań, odpadają jak najwcześniej. Kolejne rodziny przetwarzają tylko tych, którzy zostali.

Nawet bardzo skuteczny filtr nie zawsze opłaca się jednak uruchomić jako pierwszy. Załóżmy, że A zużywa 1 jednostkę obliczeń na sprawdzenie ziarna i odrzuca 90% kandydatów, a B zużywa 10 jednostek i odrzuca 99%. W prostym przypadku, gdy oba filtry są niezależne, a koszt pojedynczego sprawdzenia w przybliżeniu stały, taniej będzie najpierw odrzucić większość kandydatów za pomocą taniego A, a potem dać B do sprawdzenia niewielką resztę.

Można to zapisać tak.

```text
c — koszt obliczeniowy przetworzenia jednej pozycji na wejściu etapu
s — odsetek pozostających kandydatów
1-s — odsetek odrzuconych kandydatów

Koszt odrzucenia jednego kandydata = c / (1-s)
```

Im mniejsza wartość, tym mniej obliczeń powinno wystarczyć do odrzucenia jednego kandydata i tym bardziej warto dać filtrowi pierwszeństwo. Planner może wykorzystać te informacje do stopniowego ustalania kolejności, a obsługę złożonych warunków i optymalizację konkretnych obliczeń pozostawić głównie wewnątrz rodzin.

W praktyce trzeba jeszcze uwzględnić warunki, które już przeszły sprawdzenie, różnicę między pełnymi danymi wejściowymi a nielicznymi rozproszonymi kandydatami oraz ograniczenia istniejących implementacji łączących kilka obliczeń. Ten prosty model pomaga dobrać rozsądną, wystarczająco dobrą kolejność. Nie gwarantuje globalnego optimum dla wszystkich powiązanych warunków i urządzeń.

## Szacunki i weryfikacja mają pomagać w rzeczywistym wyszukiwaniu

Szacowanie kosztu rodzin ma przede wszystkim pomagać wyszukiwaniu, przydzielać opłacalnym obliczeniom odpowiednie miejsce i pozwalać szybko korzystać z nowych usprawnień. Można użyć zgrubnego oszacowania, jeśli ma podstawy. Sam brak wyceny nie powinien blokować wyszukiwania, które da się przeprowadzić.

Prawdopodobieństwo warunku, odsetek kandydatów przechodzących przez rodzinę i przewidywany czas do zakończenia (ETA) służą różnym celom. Rzadkość całego zestawu wymagań może wyglądać zupełnie inaczej niż zdolność konkretnej rodziny do wczesnego odrzucania kandydatów. Żeby oszacować pozostały czas, trzeba jeszcze uwzględnić wybrany plan wykonania. ETA można nadal ulepszać, ale to przede wszystkim wskazówka. Dla samego zwiększenia jego precyzji nie powinniśmy wymagać wcześniejszej wyceny każdej kombinacji warunków i przełączników.

Ziarna pozostałe po szybkim filtrowaniu przez rodziny przechodzą jeszcze końcową ocenę całego zapytania i zadeklarowanych założeń. Tylko wyniki, dla których można potwierdzić spełnienie wymagań, oznaczamy jako potwierdzone. Niepotwierdzone propozycje zachowują swój status. Jeśli samodzielnie włączysz [[map-generation|szybkie filtrowanie map z ryzykiem pominięcia wyników]], po drodze mogą odpaść niektóre pasujące ziarna. Pozostałe jak zwykle sprawdzamy na pełnej mapie.

Rodziny dają nam trwały podział pracy nad obliczeniami i optymalizacją, a także pozwalają jasno opisać te kompromisy. W miarę przybywania mechanik gry i potrzeb graczy będę uzupełniać i ulepszać kolejne rodziny, żeby coraz więcej życzeń zamieniało się w naprawdę użyteczne warunki wyszukiwania.
