# Bossowie i warianty aktów

> Podstawa opisu mechanik — Slay the Spire 2 Beta 0.115.0

W RT2 możesz wyszukać wariant pierwszego aktu, bossów poszczególnych aktów i uporządkowaną parę bossów ostatniego aktu na A10. Wszystko to powstaje na początku wyprawy, więc nie trzeba czekać na dotarcie do pomieszczenia bossa.

## Warianty aktów i zapis odkryć

| Akt | Wariant |
| --- | --- |
| Pierwszy | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| Drugi | {{act:HIVE}} |
| Trzeci | {{act:GLORY}} |

W wersji 0.115.0 tylko pierwszy akt ma losowy wariant. Poszczególne warianty mają własnych przeciwników, wydarzenia, bossów i inne elementy świata.

Gra najpierw zbiera odblokowane warianty pierwszego aktu. Jeśli masz wszystko odblokowane i oba warianty już odkryte, {{act:OVERGROWTH}} i {{act:UNDERDOCKS}} mają po 1/2 szans.

W grze jednoosobowej odblokowany, ale jeszcze nieodkryty wariant inny niż domyślny ma pierwszeństwo. Dlatego tuż po odblokowaniu {{act:UNDERDOCKS}} gra może wybrać ten wariant od razu. Po zapisaniu go jako odkrytego wraca zwykłe losowanie. Jeżeli w ustawieniach wyprawy wskazano już pierwszy akt, obowiązuje ten wybór.

## Pule bossów w poszczególnych wariantach

### {{act:OVERGROWTH}}

- {{encounter:VANTOM_BOSS}}
- {{encounter:CEREMONIAL_BEAST_BOSS}}
- {{encounter:THE_KIN_BOSS}}

### {{act:UNDERDOCKS}}

- {{encounter:WATERFALL_GIANT_BOSS}}
- {{encounter:SOUL_FYSH_BOSS}}
- {{encounter:LAGAVULIN_MATRIARCH_BOSS}}

### {{act:HIVE}}

- {{encounter:THE_INSATIABLE_BOSS}}
- {{encounter:KNOWLEDGE_DEMON_BOSS}}
- {{encounter:KAISER_CRAB_BOSS}}

### {{act:GLORY}}

- {{encounter:QUEEN_BOSS}}
- {{encounter:TEST_SUBJECT_BOSS}}
- {{encounter:AEONGLASS_BOSS}}

W normalnych warunkach w każdym akcie gra wybiera jednego z trzech bossów z odpowiedniej puli. Każdy ma 1/3 szans. {{encounter:WATERFALL_GIANT_BOSS}} należy do wariantu {{act:UNDERDOCKS}} i nie da się go połączyć z wariantem {{act:OVERGROWTH}}.

Losowanie bossa korzysta z tego samego, stale przesuwanego generatora świata co wydarzenia, zwykłe starcia, elitarni przeciwnicy i inne elementy. Zmiana wariantu zmienia zarówno pulę, jak i wcześniejsze kroki tworzenia świata. RT2 najpierw ustala faktyczny wariant, a potem odtwarza losowanie bossa zgodnie z przebiegiem tworzenia świata dla tego wariantu.

## Podwójny boss na A10

Na A10 w ostatnim akcie gra najpierw normalnie wybiera pierwszego bossa, a potem losuje drugiego spośród pozostałych dwóch. Bossowie nie mogą się powtórzyć.

Przykładowo w wariancie {{act:GLORY}} bazowa szansa na kolejność {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} wynosi **1/3 × 1/2 = 1/6**. Kolejność ma znaczenie. RT2 pozwala osobno wskazać pierwszego i drugiego bossa, a także połączyć warunki dotyczące bossów z wariantem aktu.

## W której walce pojawi się pierwszy silny przeciwnik?

W analizie ziarna możesz osobno zobaczyć kolejność zwykłych i elitarnych walk. Na początku zwykłych walk jest seria słabych przeciwników. W wariancie {{act:UNDERDOCKS}} pierwszy silny przeciwnik zajmuje czwarte miejsce w kolejce zwykłych walk, a w {{act:HIVE}} już trzecie. Zwykła walka pod znakiem zapytania też przesuwa kolejkę o jedno miejsce. Jeśli przez cały czas omijasz potwory, części późniejszych grup możesz nie zobaczyć przez cały akt.
