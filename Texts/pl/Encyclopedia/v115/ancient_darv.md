# Darv — przydział do aktu i oferta artefaktów

W niemodyfikowanej wersji 0.115.0 Darv jest jedynym Starożytnym ze wspólnej puli. Może pojawić się w drugim lub trzecim akcie. **Przydział do aktu oznacza jedynie wejście do puli tego aktu. Nie gwarantuje spotkania.** Poniższe prawdopodobieństwa dotyczą gry bez modów z odblokowaną całą zawartością. Zobacz [[default-environment]].

## Po przydziale trzeba jeszcze wylosować Starożytnego

Przy tworzeniu świata gra rozpatruje kolejno drugi i trzeci akt. Najpierw decyduje, czy przydzielić Darva do drugiego aktu. Jeśli go tam nie przydzieli, rozstrzyga, czy trafi do trzeciego. Po przydziale Darv znika ze wspólnej puli i nie może już trafić do późniejszego aktu.

| Wynik | Szansa na przydział | Ostateczna szansa na spotkanie |
| --- | --- | --- |
| Drugi akt | 1/2 | ok. 1/8 |
| Trzeci akt | 1/4 | ok. 1/16 |
| Bez przydziału do obu aktów | 1/4 | — |

Przykładowo po przydziale do drugiego aktu Darv dołącza do Orobasa, Paela i Tezcatary. Dopiero z tej czwórki gra losuje Starożytnego, którego faktycznie spotkasz w tym akcie.

## Pule artefaktów w obu aktach

Oba akty mają siedem wspólnych podstawowych możliwości.

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

{{relic:PANDORAS_BOX}} jest niedostępna, gdy modyfikator gry opróżnia talię gracza.

W drugim akcie dochodzą {{relic:ECTOPLASM}}, {{relic:SOZU}}, {{relic:PHILOSOPHERS_STONE}} i {{relic:VELVET_CHOKER}}, co zwykle daje **11 artefaktów w zwykłej puli**. W trzecim akcie odpadają {{relic:ECTOPLASM}} i {{relic:SOZU}}, ale zostają {{relic:PHILOSOPHERS_STONE}} i {{relic:VELVET_CHOKER}}, więc zwykle jest ich **9**.

## Tasowanie i wariant z artefaktem {{relic:DUSTY_TOME}}

Gra najpierw wybiera po jednym artefakcie z każdej grupy kandydatów, a potem tasuje wybrane artefakty. W grze bez modów w każdej grupie jest tylko jeden artefakt, ale losowanie i tak się odbywa i przesuwa własny generator wydarzenia Darva. W prognozie nie można pominąć tych losowań.

Następnie są dwie równie prawdopodobne możliwości. Gra **zostawia pierwsze trzy artefakty** albo **zostawia pierwsze dwa i na trzecim miejscu dodaje {{relic:DUSTY_TOME}}**. {{relic:DUSTY_TOME}} nie bierze udziału w zwykłym tasowaniu i ma po prostu **1/2** szans na pojawienie się. Może wystąpić razem z dwoma wskazanymi artefaktami ze zwykłej puli. Na trzeci taki artefakt nie ma już miejsca.

Gdy do zwykłej puli kwalifikuje się n artefaktów, szansa na pojawienie się jednego wskazanego to średnia z obu wariantów, czyli **(3/n + 2/n) ÷ 2 = 5/(2n)**. Przy domyślnych założeniach daje to około **22,7%** w drugim akcie i **27,8%** w trzecim. Po wykluczeniu kandydatów takich jak {{relic:PANDORAS_BOX}} trzeba przeliczyć szanse.

## Jak daleko sięga sprawdzanie w RT2?

W RT2 możesz wskazać akt, w którym spotkasz Darva, i zażądać jednego lub kilku artefaktów w tej samej ofercie. Gdy w ofercie pojawi się {{relic:DUSTY_TOME}}, gra przygotuje też zawartość na podstawie Rewards RNG danego gracza i dostępnej puli kart Starożytnych. **Wyszukiwanie księgi w ofercie nie sprawdza kart w jej wnętrzu**. Wspólną zasadę losowania opisuję w [[why-predictable]], a różnicę między wyborem Starożytnego, dostępnością opcji i ofertą w [[ancient]].

Po wybraniu artefaktu {{relic:ASTROLABE}} lub {{relic:PANDORAS_BOX}} możesz też wskazać wynik zmiany kart. O celach, liczbie kart i wpływie wcześniejszych zmian na wynik przeczytasz w artykule [[transform|Łączenie zmian kart]].
