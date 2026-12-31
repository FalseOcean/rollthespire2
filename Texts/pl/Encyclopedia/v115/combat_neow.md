# Neow — jak początek wyprawy zmienia późniejsze nagrody za walkę?

Nagrody za walkę nie mają osobnego „ziarna pierwszej walki” niezależnego od początku wyprawy. Korzystają z kolejnych liczb ze strumienia nagród (Rewards), a właśnie u Neow jest spora szansa, że gra użyje tego strumienia jeszcze przed pierwszą walką.

Na przykład {{relic-icon:KALEIDOSCOPE}} tworzy karty innych postaci, {{relic-icon:HEFTY_TABLET}} tworzy nagrodę w postaci rzadkich kart, a {{relic-icon:SMALL_CAPSULE}} i {{relic-icon:LARGE_CAPSULE}} losują rzadkość artefaktów. Wszystko to może przesunąć Rewards jeszcze przed walką. Zmień początek wyprawy na tym samym ziarnie, a pierwsza walka może zacząć odczyt od innej pozycji.

Chciałbym, żeby wyszukiwanie nagród za walkę uwzględniało twoje wymagania dotyczące początku wyprawy. Zwłaszcza gdy już wymagasz zdobycia artefaktu {{relic-icon:PRAYER_WHEEL}}, bardziej przydatne jest pytanie „Mając Młynek modlitewny, po której zwykłej walce znajdę potrzebną kartę?”. Młynek daje dodatkowe karty, więc nie można liczyć nagród tak, jakby go nie było. Efekty takie jak {{relic-icon:SILKEN_TRESS}} też pokazują, że samo zliczenie losowań nie wystarczy. Trzeba jeszcze znać zasady przyznawania nagród obowiązujące po spotkaniu z Neow.

## Wskazujesz początek, od niego liczymy dalej

Wskazane przez ciebie artefakty i wyniki spotkania z Neow są punktem wyjścia do obliczania kolejnych nagród za walkę. Losowania potrzebne do ich utworzenia, uwzględnione w modelu efekty dotyczące nagród i dozwolona kolejność odbioru z Kości Neow muszą się odnosić do jednego przebiegu spotkania. Nie można osobno znaleźć sposobu na spełnienie warunków początku wyprawy i osobno warunków walki, a potem połączyć ich w jeden potwierdzony wynik.

Zasada, że nie wybieramy za ciebie dodatkowych, niewskazanych wyników, dotyczy działań opcjonalnych. Jeśli na przykład zażądasz tylko jednej karty z Kalejdoskopu, RT2 założy, że bierzesz tę kartę i pomijasz drugą, niewskazaną grupę. Nie dobierze ci z własnej inicjatywy jeszcze jednej karty. **Osobną sprawą są nieuniknione konsekwencje zadeklarowanego odbioru.** Nie można pominąć automatycznych efektów zdobycia artefaktu i ich wpływu na nagrody tylko dlatego, że nie dopisano osobnego warunku. Zakres natychmiastowych efektów obsługiwanych obecnie przez model opisuję w [[neow-capsule]]. Jeśli wpływu istotnego dla wyniku nie da się potwierdzić, pozostaje on niepewny, a twoje wymagania pozostają w mocy. Przykład konkretnych działań znajdziesz w [[neow-bones-curse]].

## Co liczymy, jeśli nie wskażesz wyboru u Neow?

Domyślnie sprawdzamy tylko faktycznie dostępne u Neow początki wyprawy, które nie zmieniają nagród po walce. Końcowa weryfikacja sprawdza rzeczywiste opcje na danym ziarnie. Neutralny początek ani nie zużywa zawczasu liczb ze strumienia nagród, ani nie zmienia zasad przyznawania nagród. Na przykład Młynek modlitewny zmienia karty oferowane po walce.

Kiedyś zamierzałem obsługiwać tylko takie neutralne początki. Potem zmieniłem zdanie. Czasem gracza obchodzi jedynie to, czy po walce dostanie upatrzoną kartę. A co wybrać na początku? Wystarczy wziąć to, co podaje wynik.

Jeśli chcesz dostosować początek wyprawy do celu, w ustawieniach RT2 na stronie wyszukiwania możesz włączyć opcję „Dopuść każdy możliwy początek”. Końcowa weryfikacja poszuka jednego przebiegu, który spełni wszystkie warunki naraz. Może to potrwać dłużej. Jeśli wskażesz początek ręcznie, zawsze sprawdzamy wybrany wariant.

Wyniki spotkania z Neow opisuję w [[neow]], założenia o ciągłości między walkami w [[combat]], a artefakty zmieniające nagrody w [[combat-rarity-relics]].
