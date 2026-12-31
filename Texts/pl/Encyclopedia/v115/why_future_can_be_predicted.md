# Dlaczego da się przewidzieć przyszłość?

Dlaczego oferta kolejnego handlarza może się zmienić, choć u fałszywego handlarza nic nie kupujesz? Fałszywy handlarz wybiera towar za pomocą własnych losowań wydarzenia, ale do ustalania cen używa `Shops`. Gdy widzisz ceny, strumień losowań, z którego skorzysta następny zwykły handlarz, już się przesunął.

Wiele losowań w Iglicy ma punkt początkowy wyznaczony przez ziarno. Żeby obliczyć wynik, trzeba wiedzieć, z którego strumienia dana czynność pobiera liczby, jak daleko ten strumień już zaszedł i spośród czego wybiera. Wyszukiwanie polega na braniu kolejnych ziaren, obliczaniu interesującego cię fragmentu procesu i sprawdzaniu, czy uzyskasz wymarzony wynik. O tym, jak tekst ziarna staje się punktem początkowym, przeczytasz dalej w artykule [[seed-history|Ziarna — czego właściwie szukamy?]].

Tworzenie kart u zwykłego handlarza i losowanie rzadkości zwykłych artefaktów przesuwają strumień handlarzy. Nagrody za walkę powstają za pomocą `Rewards`. Kiedy widzisz nagrodę, liczby losowe zostały już zużyte. Nawet jeśli ją pominiesz, dalsze nagrody będą liczone od pozycji, do której strumień już dotarł.

Jeśli zmienisz jedną kartę Liściem zmiany, a później otworzysz Puszkę Pandory, puszka będzie dalej korzystać z twojego strumienia `Transformations`. Zmiana kart w Zagajniku Imitatorów korzysta z własnego strumienia wydarzenia. Nawet gdy w dwóch wyprawach Puszka Pandory zaczyna od tej samej pozycji losowań, o liczbie kart do zmiany decyduje jeszcze to, ile usuwalnych zwykłych Uderzeń i Obron zostało w talii.

## Ile liczb losowych zużywa jedno tasowanie?

Efekty takie jak Barwy wojenne, które tasują kandydatów, pobierają z pierwotnego strumienia jedną liczbę. Uruchamiają nią tymczasowy strumień, który wykonuje całe tasowanie. Jeden kandydat więcej może zmienić wynik tasowania, ale pierwotny strumień nadal przesuwa się tylko o jeden krok. Kości Neow losują końcową klątwę z tego samego osobistego strumienia, którego wcześniej użyły Barwy wojenne. O tym, jak wypełnić warunki kapsuły przy wyszukiwaniu klątwy, przeczytasz w [[neow-bones-curse|Końcowej klątwie z Kości Neow]].

Gdy próbujemy zajrzeć dalej, niektóre pytania wymagają jeszcze wiedzy o tym, którą drogą pójdziesz, ile walk stoczysz i co wybierzesz w wydarzeniach. Kiedy już potrafimy obliczyć wynik na podstawie tych wyborów, pozostaje pytanie, czy w wyszukiwarce da się wprost wyrazić twój warunek. Przykłady znajdziesz w [[events|Wydarzeniach]] i [[event-transform-results|Zmianach kart w wydarzeniach]].
