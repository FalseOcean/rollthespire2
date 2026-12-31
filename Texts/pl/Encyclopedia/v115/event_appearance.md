# Kiedy pojawi się wydarzenie? Kolejka a faktyczne spotkania

Przewidzenie kolejki wydarzeń każdego aktu dla danego ziarna jest stosunkowo tanie obliczeniowo i bardzo przydatne. Kiedy jednak pytasz „Czy pod pierwszym znakiem zapytania spotkam konkretne wydarzenie?”, trzeba już obliczyć i ocenić coś innego. Najpierw pod znakiem zapytania musi wypaść pomieszczenie z wydarzeniem. Potem gra pominie w kolejce wydarzenia, których warunków w tej chwili nie spełniasz lub które masz już za sobą. Dlatego pozycja N w kolejce nie wskazuje wydarzenia, które faktycznie spotkasz pod N-tym znakiem zapytania.

Znaczenie ma też trasa. Na niektórych drogach nie ma znaków zapytania, na innych jest ich niewiele. Obecność wydarzenia w kolejce nie oznacza, że trafisz na nie niezależnie od obranej drogi. Przy wydarzeniach zależnych od wcześniejszego przebiegu wyprawy trzeba jeszcze znać ilość złota, zdrowie, talię i inne warunki w chwili wejścia oraz listę odwiedzonych wydarzeń. Uwzględnienie tego wszystkiego w szybkim wyszukiwaniu ziaren to dodatkowy koszt obliczeń.

Dlatego przy wyszukiwaniu konkretnych wydarzeń zdecydowałem się pokazywać kolejkę. Wyszukiwarka odtwarza kolejność kandydatów dla bieżącej konfiguracji, uwzględnia pozycję wydarzenia początkowego dla danego wariantu startu i wyklucza pozycje, o których już wiadomo, że nie spełniają stałych warunków. Ocena warunków zależnych od przyszłego stanu pozostaje po twojej stronie. Moim zdaniem to już wystarczy, żeby pomóc graczom wypatrzyć okazję. Czy faktycznie trafisz na wydarzenie, trzeba ocenić z uwzględnieniem mapy i przebiegu wyprawy. Każdy akt ma własną kolejkę. Nawet gdy kilka aktów dzieli pulę kandydatów, nie oznacza to wspólnej kolejki.

## Najpierw sprawdź rodzaj pomieszczenia pod znakiem zapytania

Czasem nie potrzebujesz gwarancji konkretnego wydarzenia. Chcesz tylko uniknąć walki lub skrzyni pod pierwszymi znakami zapytania. Na stronie wydarzeń możesz więc zażądać, żeby **w pierwszym akcie pod pierwszym znakiem zapytania, pierwszymi 2 lub pierwszymi 3 zawsze było pomieszczenie z wydarzeniem**.

Liczymy w kolejności wchodzenia pod znaki zapytania, pomijając ograniczenia rodzaju pomieszczenia wynikające z sąsiedztwa handlarza. Posiadanie artefaktu {{relic:JUZU_BRACELET}} zakładamy tylko wtedy, gdy wyraźnie wskażesz jego zdobycie na początku. W grze wieloosobowej wystarczy, że wskaże to jeden gracz na dowolnym miejscu. Nie symulujemy zdobycia ani utraty tego artefaktu po drodze.

Przy zmianie aktu prawdopodobieństwa rodzajów pomieszczeń wracają do wartości początkowych, ale strumień znaków zapytania biegnie dalej od pozycji z poprzedniego aktu. Pomieszczenia w drugim i trzecim akcie zależą więc od liczby wcześniej odwiedzonych znaków zapytania. Dlatego wprowadziłem ten warunek wyszukiwania tylko dla pierwszego aktu. Mając już ziarno, możesz wybrać na [[map|mapie]] trasy wcześniejszych aktów i wtedy sprawdzić wynik.

Odpowiadamy tu na pytanie, jakim pomieszczeniem stanie się najpierw znak zapytania. Czy na mapie wystarczy znaków zapytania i czy w danej chwili trafisz na wymarzone wydarzenie, zależy wciąż od trasy i spełnienia warunków wydarzenia.

O wyszukiwaniu wydarzeń przeczytasz w [[events|Wydarzeniach]], a o korzystaniu z mapy w informacjach o ziarnie w artykule [[map|Mapa]].
