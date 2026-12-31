# Nagrody za walkę — rzadkie karty i artefakty zmieniające nagrody

Dlaczego tak trudno zobaczyć rzadką kartę w pierwszych kilku zwykłych walkach i dlaczego po zdobyciu Młynka modlitewnego zmieniają się też późniejsze nagrody? Za każdym razem, gdy gra tworzy kartę w ramach zwykłej nagrody, uwzględnia jej rzadkość przy obliczaniu szans dla kolejnej karty.

## Modyfikator rzadkości

| Parametr | A0–A6 | A7+ |
| --- | --- | --- |
| Bazowa szansa na rzadką kartę w zwykłej walce | 3% | 1,49% |
| Wzrost modyfikatora za każdą kartę inną niż rzadka | +1 pkt proc. | +0,5 pkt proc. |
| Modyfikator początkowy / po wylosowaniu rzadkiej karty | -5% | -5% |
| Maksymalny modyfikator | +40% | +40% |

Przy zwykłej nagrodzie gra najpierw losuje rzadkość karty, a potem konkretną kartę. Szansa na rzadką kartę to wartość bazowa plus bieżący modyfikator. Weźmy A0. Tuż po resecie 3% plus -5% daje wynik poniżej zera, więc w całej grupie trzech zwykłych kart nagrody nie trafi się żadna rzadka. Każda utworzona karta inna niż rzadka podnosi modyfikator o 1 punkt procentowy. Po trzech kartach szansa na rzadką przy następnej karcie wynosi już 1%. Jeśli pierwsza karta w grupie jest rzadka, dla dwóch pozostałych natychmiast obowiązuje zresetowany modyfikator. Tak samo będzie, jeśli pominiesz całą grupę i nie weźmiesz żadnej karty.

Nagrody za bossów mają własne zasady. Boss, za którego pokonanie dostajesz karty, od razu daje rzadkie karty i resetuje modyfikator do -5%.

## {{relic-icon:PRAYER_WHEEL}} i Długotrwałe cukierki

{{relic:PRAYER_WHEEL}} po walce ze zwykłymi potworami daje całą dodatkową grupę trzech kart. Obowiązują ją zasady zwykłej walki. Korzysta z kolejnych liczb z Rewards i dalej odczytuje oraz aktualizuje modyfikator rzadkości.

Gdy zadziałają {{relic-icon:LASTING_CANDY}}, do nagrody dochodzi jedna karta mocy, więc zamiast trzech kart masz cztery. W zwykłej walce dla tej karty obowiązuje bezpośrednio szansa bazowa, czyli 3% na A0–A6 i 1,49% na A7+. Dlatego nawet gdy wśród trzech zwykłych kart nie może się jeszcze trafić rzadka, karta mocy z cukierków nadal ma szansę. Zużywa liczby z Rewards, ale niezależnie od wylosowanej rzadkości nie zmienia zwykłego modyfikatora.

{{relic:WING_CHARM}} wybiera z kolei spośród kart nagrody jedną, na którą można nałożyć zaklęcie Sprint, i ją zaczarowuje. Jeśli choć jedna karta się nadaje, wybór korzysta z twojego strumienia Rewards, a obliczenia kolejnych nagród ruszają z nowej pozycji.

## {{relic-icon:WHITE_BEAST_STATUE}} i szansa na miksturę

Szansa na miksturę w zwykłej walce zaczyna się od 40%. Jeśli po pierwszej walce nie wypadnie mikstura, następnym razem szansa wyniesie 50%. Jeśli wypadnie, następnym razem będzie to 30%. Każde kolejne losowanie działa podobnie. Brak mikstury zwiększa szansę, wylosowanie jej zmniejsza, za każdym razem o 10 punktów procentowych.

{{relic:WHITE_BEAST_STATUE}} daje miksturę bezpośrednio. Gra pomija losowanie, czy mikstura wypadnie, a dotychczasowa szansa pozostaje bez zmian. Nadal trzeba potem wylosować rzadkość i konkretną miksturę.

## Które efekty uwzględnia RT2?

Najpierw sprawdź, co faktycznie udało ci się zdobyć u Neow. Przykładowo z {{relic-icon:SMALL_CAPSULE}} może wypaść {{relic:PRAYER_WHEEL}}, za pośrednictwem {{relic-icon:NEOWS_BONES}} możesz dostać {{relic-icon:LARGE_CAPSULE}} i wylosować {{relic:LASTING_CANDY}}, a w kapsule może też trafić się {{relic:WHITE_BEAST_STATUE}}.

Wyszukiwarka włącza do ciągu nagród uwzględnione w modelu efekty posiadania artefaktów faktycznie zdobytych na początku. Na przykład w grze jednoosobowej nawet jeśli nie określisz zawartości kapsuły, a faktycznie wypadnie z niej Młynek modlitewny, doliczymy dodatkową grupę kart z młynka. Jeśli nie da się ustalić wpływu początku wyprawy na nagrody, związane z nim wyniki pozostaną niepotwierdzone. Efekty uruchamiane w chwili zdobycia artefaktu opisuję osobno w [[neow-capsule]].

Jeśli wymagasz jedynie, żeby Młynek modlitewny znalazł się w przyszłej kolejce artefaktów, mowa o szansie na zdobycie go później. Nagrody za pierwsze kilka walk nadal liczymy na podstawie artefaktów, które naprawdę masz na początku wyprawy.

## {{card:THE_HUNT}} — warunki w walce

Gdy {{card:THE_HUNT}} zabije przeciwnika i uruchomi swój efekt, też dostaniesz dodatkową grupę trzech kart. Zasady tworzenia tej grupy są znane, ale to, czy efekt się uruchomi, zależy od tego, czy w walce dobierzesz kartę, zagrasz ją i dobijesz nią przeciwnika. Przy wyszukiwaniu nagród za walkę RT2 zakłada, że taka dodatkowa nagroda jeszcze się nie pojawiła.
