# Ziarna — czego właściwie szukamy?

Kiedy mówimy o „ziarnie”, zwykle widzimy coś takiego.

> [[seed:001W48N6QUWB]]

Ot, ciąg znaków.

Łatwo wtedy pomyśleć tak.

> Inny ciąg znaków to inna wyprawa.
> Im więcej różnych ciągów wypróbuję, tym więcej różnych wyników na pewno dostanę.

Kiedy jednak naprawdę zabierzesz się do pisania wyszukiwarki ziaren, okaże się, że sprawa wygląda trochę dziwniej.

## Jak duże właściwie jest ziarno?

STS2 domyślnie tworzy ziarna o długości **12 znaków**. Ziarna naturalne w RT2 podlegają tym samym zasadom.

Na każdej pozycji mamy do wyboru **34 znaki standardowego alfabetu**. Żeby przy przepisywaniu ziarna gracze nie mylili ze sobą takich znaków jak

> `O` i `0`, `I` i `1`,

gra zamienia tekst na wielkie litery, zastępuje `O` przez `0`, a `I` przez `1` i usuwa białe znaki z początku i końca.

Jednak **domyślny format generowania to tylko jeden z dopuszczalnych formatów wejściowych**. W polu własnego ziarna gra przyjmuje też teksty o innych długościach. Nie ogranicza cię do tych 12 znaków.

Dla samych tych 12 znaków liczba możliwości wynosi

> **34¹² ≈ 2,386 × 10¹⁸**

czyli w przybliżeniu

> **2,38 tryliona różnych ciągów znaków.**

To już bardzo dużo. Tyle kombinacji daje sam format. Przy automatycznym generowaniu gra dodatkowo odfiltrowuje niestosowne słowa.

Gra nie używa jednak bezpośrednio tych 12 znaków do uzyskania każdego losowego wyniku.

Robi jeszcze jeden krok.

## Za ziarnem kryje się jeszcze skrót

Gra przekształca znormalizowany tekst ziarna za pomocą funkcji skrótu w wewnętrzną wartość liczbową.

Dla zwykłego ziarna używa xxHash64 i otrzymuje **64-bitową** wartość bazową.

Oznacza to, że wewnętrzna wartość bazowa może przyjąć

> **2⁶⁴ ≈ 1,845 × 10¹⁹**

różnych wartości.

I tu pojawia się bardzo ciekawa zależność.

> **Przestrzeń 64-bitowych wartości bazowych jest w rzeczywistości większa niż przestrzeń zapisów standardowych 12-znakowych ziaren.**

`34¹²` to zaledwie około **12,94%** liczby `2⁶⁴`. Nawet gdyby każdy standardowy ciąg znaków dawał inną wartość bazową, moglibyśmy pokryć najwyżej taką część. Jeśli występują kolizje skrótów, faktyczne pokrycie jest jeszcze mniejsze.

Nie każdej możliwej 64-bitowej wartości bazowej odpowiada więc standardowe 12-znakowe ziarno.

Innymi słowy,

> **wewnątrz gry istnieje cały „wszechświat punktów początkowych losowań”, większy niż przestrzeń standardowych zapisów ziaren. W standardowym formacie możemy dotrzeć tylko do jego części.**

To nie znaczy, że wszystkie możliwe teksty wpisywane w polu własnego ziarna też pozwalają dotrzeć tylko do tych 12,94%. Jednak już z samych rozmiarów obu przestrzeni wiadomo, że wielu wartościom bazowym nie odpowiada żadne standardowe 12-znakowe ziarno.

RT2 może obliczyć wartość bazową z tekstu ziarna lub najpierw znaleźć wartość spełniającą warunki, a potem dobrać do niej tekst, który można wpisać w grze.

Załóżmy, że chcę dostać kartę „Piec” z reliktu „Liść zmiany” od Neow. Mogę sprawdzić każde ziarno albo zacząć od wypraw, w których pierwsze przekształcenie daje „Piec”, a potem sprawdzić, czy Neow oferuje „Liść zmiany” i czy reszta warunków jest spełniona.

Dla ziaren naturalnych trzeba jeszcze znaleźć 12-znakowy zapis, który gra może wylosować. W trybie Pro [[searching|zakres rozszerzony]] dopuszcza dłuższe zapisy, dzięki czemu można zagrać w niedostępne wcześniej wyprawy.

Różne teksty wciąż mogą dać ten sam skrót. Przy tej samej wersji, konfiguracji i tych samych istotnych działaniach mogą więc z tego samego punktu początkowego losowań uzyskać te same interesujące nas wyniki. Więcej o związku stanu losowań z działaniami w [[why-predictable]].

## Co właściwie robi wyszukiwarka?

Bardzo lubię wyobrażać sobie całą przestrzeń zapisów ziaren jako rozgwieżdżone niebo.

Każde ziarno, które można wpisać, jest jedną gwiazdą. Niektóre gwiazdy mają różne nazwy, a mogą prowadzić do tego samego punktu wyjścia.

Przez większość czasu wcale nie pytamy

> „Co takiego znajduje się na całej tej planecie?”

Mamy po prostu życzenie.

> „Pomóż mi znaleźć na tym niebie gwiazdy o pewnej właściwości”.

Tym właśnie zajmuje się **wyszukiwarka**.

Możemy na przykład zażądać, żeby

> na początku dało się zdobyć wskazany artefakt od Neow,
> w {{relic:NEOWS_BONES}} pojawiły się dwa konkretne artefakty,
> {{relic:LEAFY_POULTICE}} dał po zmianie konkretną kartę,
> w pierwszym akcie czekał konkretny boss.

Wyszukiwarka bierze kolejne ziarna, odtwarza ten fragment stanu losowań, który naprawdę jest potrzebny do sprawdzenia warunku, i pyta

> **Pasuje?**

Gdy już wiadomo, że nie pasuje, od razu przechodzi do następnego. Jeśli jeszcze nie da się rozstrzygnąć, zostawia ziarno do późniejszej weryfikacji.

Właśnie dlatego niektóre warunki, które wyglądają na bardzo skomplikowane, w praktyce da się sprawdzić błyskawicznie.

Na przykład taki ciąg

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → wskazany wynik zmiany karty

z punktu widzenia gracza to już sporo warunków.

Ale wszystkie spełniają się bardzo wcześnie, a historia losowań do odtworzenia jest krótka. Konkretne opcje i założenia zmian kart znajdziesz w [[neow-offer]] i [[neow-transform]].

Komputer ledwie zdążył „wylądować” na tej gwieździe, a już wie, czy to ta, której szukaliśmy.

## Prognozowanie to inne zadanie

Przy prognozowaniu mamy przed sobą

> **jedno, już ustalone ziarno.**

Przestajemy pytać

> „Czy spełnia wymagania?”

Zaczynamy za to pytać

> „Co właściwie kryje się w tym ziarnie?”

Jeśli wyszukiwanie polega na wypatrywaniu gwiazd na niebie, to prognozowanie przypomina raczej

> **prawdziwe lądowanie na wybranej gwieździe i wyprawę w jej głąb.**

Tuż po wylądowaniu wiele rzeczy łatwo zobaczyć.

Na przykład

> co zaoferuje Neow,
> kto będzie bossem,
> jak ułożone są artefakty w początkowym worku,
> jak wygląda mapa.

To wszystko w zasadzie wiadomo już na początku wyprawy. Żeby to przewidzieć, nie trzeba zaglądać głęboko.

Jeśli jednak zapytasz dalej

> **Jakie złote karty dostanę w nagrodę po pokonaniu bossa pierwszego aktu?**

sprawa wygląda już zupełnie inaczej.

Bo żeby poznać tę nagrodę, nie wystarczy znać

> ziarna i bossa.

To za mało.

Zanim gracz dotrze do bossa, może mieć za sobą wiele nagród za walkę, a te stale przesuwają odpowiedni stan losowań Rewards. Standardowa nagroda w postaci złotych kart za bossa ma z góry ustaloną szansę na rzadkie karty. Nie można tu po prostu zastosować modyfikatora rzadkości nagromadzonego przy zwykłych nagrodach. Jednak wcześniejsze losowania nadal wpływają na to, które konkretnie złote karty wypadną.

Którą trasą pójdziesz, ile walk stoczysz, czy po drodze uruchomisz dodatkowe nagrody, czy zdobędziesz artefakty zmieniające nagrody…

To wszystko może wpłynąć na ostateczny wynik kart po bossie. Założenia dotyczące nagród opisuję w [[combat]].

Żeby prognoza mogła odpowiedzieć na to pytanie, nie wystarczy więc „przeskoczyć na koniec pierwszego aktu i zerknąć”.

Trzeba wiedzieć,

> **jak udało ci się tutaj dotrzeć.**

### Im głębiej sięgamy z prognozą, tym więcej kosztuje „historia”

Dlatego trudność przewidywania danego wyniku nie zależy wyłącznie od tego,

> jak daleko od początku wyprawy do niego dojdzie.

Ważniejsze jest to,

> **ile wcześniejszego stanu trzeba ustalić, żeby uzyskać ten wynik.**

Coś, co zdarza się bardzo późno, ale korzysta z niezależnego generatora liczb losowych (RNG), może być niezwykle łatwe do przewidzenia.

I odwrotnie, nawet nagroda w pierwszym akcie może być trudna do ustalenia wprost, jeśli zależy od stanu gromadzonego po drodze.

Dziś w [[analysis|analizie ziarna]] możesz najpierw obejrzeć to, co już wiadomo. Po rozpoczęciu wyprawy jednoosobowej możesz od bieżącego stanu obliczyć korzyści w tym akcie według [[path-prediction|narysowanej przez siebie trasy]] i wyborów. Z decyzjami, których jeszcze nie ma, nadal musimy poczekać na ciebie.

## Czy wyszukiwarka na pewno znajdzie wszystko?

Chcę jak najszybciej pomóc ci znaleźć ziarno, na którym naprawdę masz ochotę zagrać. Każde wyszukiwanie ma najpierw określony zakres. Tanimi obliczeniowo warunkami odrzucamy kandydatów, którzy wyraźnie nie pasują, a potem sprawdzamy pozostałe ziarna. Oznaczenie „Potwierdzone” mówi, że wynik przeszedł końcową weryfikację w modelu dla tego zapytania. Jeśli brakuje informacji do ukończenia weryfikacji albo świadomie ją pominiesz, wynik będzie oznaczony jako „Niepotwierdzone”.

Weźmy konkretny wybór, w którym coś zyskujesz i coś tracisz. Szukając ziarna według mapy, możesz włączyć „Szybkie filtrowanie map z ryzykiem pominięcia wyników”. Wstępny filtr korzysta z mapy na pośrednim etapie tworzenia i może za wcześnie odrzucić ziarna, które na końcu jednak by pasowały. Jeśli chcesz zachować te szanse, zostaw tę opcję wyłączoną, żeby wyszukiwarka oceniała pełną mapę. Zobacz [[map-generation|Tworzenie mapy]].

Jeżeli połączysz kilka bardzo rzadkich warunków i jedno wyszukiwanie niczego nie znajdzie, najpierw sprawdź, jak duży zakres został przeszukany i jakich założeń wymaga cel. Udowodnienie, że na całym niebie nie ma ani jednej takiej gwiazdy, to osobne zadanie. Zobacz [[reading-guide]] i [[faq]].

## Dlaczego nie dostosowuję już RT2 do wersji 0.107?

Powody dotyczą zarówno pracy nad programem, jak i samej przestrzeni ziaren.

W sprawdzonych wersjach 0.107.1 i 0.108.0 ziarno ostatecznie dawało **32-bitową wartość bazową**.

Teoretyczna górna granica to zaledwie

> **2³² ≈ 4,29 miliarda**

Od wersji 0.109.0 zwykłe ziarna korzystają z 64-bitowego skrótu.

Z poziomu

> 4,29 miliarda

przeszliśmy do znacznie większej przestrzeni wewnętrznych wartości bazowych.

Do zwykłej gry 4,29 miliarda to już bardzo dużo.

Jednak w przypadku takiej wyszukiwarki jak RT2, w której dokładamy kolejne warunki, szybko robi się ciasno.

Załóżmy, że jakiś warunek jest spełniony średnio

> raz na dziesięć milionów różnych punktów początkowych.

Po dołożeniu kolejnych rzadkich wymagań może zostać bardzo niewiele szans. Warunki nie muszą być niezależne, więc nie można po prostu mnożyć kolejnych prawdopodobieństw. Jednak w dawnej przestrzeni liczącej najwyżej około 4,29 miliarda wartości bazowych

> **brak choćby jednego wyniku w całej przestrzeni**

naprawdę nietrudno sobie wyobrazić. Nawet dłuższy tekst ziarna nie pozwala przekroczyć tej granicy. Nowsza wersja daje więcej okazji do poszukiwań, ale też nie gwarantuje rozwiązania dla dowolnej kombinacji.

Jednocześnie w RT2 trzeba już utrzymywać

> wyszukiwanie na GPU,
> coraz bardziej złożone prognozy dla Neow i artefaktów,
> grę wieloosobową,
> mapy,
> zgodność ze środowiskami z modami,
> coraz więcej warunków łączących różne mechaniki.

Przeniesienie tego wszystkiego z powrotem do wersji 0.107 z zachowaniem pełnej zgodności byłoby bardzo trudne. Sama zmiana funkcji skrótu to dopiero początek.

Interfejsy gry, pule, zużycie liczb losowych i mechaniki starszej wersji trzeba by ponownie sprawdzić, dostosować, a potem utrzymywać przez długi czas.

Czy warto ponosić takie koszty zgodności i utrzymania dla wyraźnie mniejszej przestrzeni ziaren, w której po połączeniu skrajnych wymagań może w ogóle nie być rozwiązania?

> **Moim zdaniem niewiele już można na tym zyskać.**

Dlatego obecnie większość pracy nad RT2 skupia się na późniejszych wersjach.

Nie twierdzę, że ziarna z 0.107 są bezwartościowe.

Po prostu dla narzędzia, którego celem w coraz większym stopniu jest

> **„pomóc graczom znaleźć wyjątkowo nietypowe, bardzo konkretne ziarna”,**

większa przestrzeń ziaren w nowych wersjach sama w sobie jest ogromnie ważna.
