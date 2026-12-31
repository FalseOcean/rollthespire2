# Handlarze — które wyniki łatwo się zmieniają?

Zwykle łatwiej przewidzieć postęp Shops według liczby wizyt u handlarzy niż postęp Rewards. Jednak gra korzysta z Shops także poza tworzeniem początkowej oferty zwykłego handlarza. Dlatego gdy mówię, że bezbarwne karty można przewidywać w sposób stabilny, przyjmuję jedno założenie. Pomiędzy tymi wizytami nic dodatkowo nie przesuwa Shops.

## Fałszywy handlarz już policzył ceny, choć jeszcze niczego nie sprzedał

Sześć fałszywych artefaktów fałszywego handlarza losuje własny strumień wydarzenia ze zbioru podróbek. Nie pobiera ich z worka artefaktów gracza przeznaczonych dla handlarza. Jednak przy tworzeniu towarów wahanie ceny każdego z nich korzysta ze strumienia Shops gracza.

Dlatego po spotkaniu z fałszywym handlarzem, nawet bez żadnego zakupu, kolejni zwykli handlarze mogą odczytać liczby losowe z innej pozycji, a przewidziane wcześniej bezbarwne karty mogą się zmienić. Utworzenie tych sześciu towarów jest proste. Trudno natomiast ustalić, czy wydarzenie rzeczywiście pojawi się na wybranej przez ciebie trasie. Wyszukiwanie ofert handlarzy obecnie nie odtwarza tej historii dla każdego ziarna.

## Uzupełnianie towaru przez Kuriera dalej przesuwa Shops

{{relic-icon:THE_COURIER}} uzupełnia miejsce po zakupionym towarze. Sama zniżka nie wymaga liczb losowych, ale trzeba jeszcze ustalić nowy towar lub jego cenę. Nawet gdy kupujesz coś innego niż bezbarwną kartę, uzupełnianie przesuwa Shops i wpływa na bezbarwne karty u kolejnych handlarzy.

Trzeba tu odróżnić uzupełnienie miejsca na artefakt od dostawienia kolejnego artefaktu dostępnego wyłącznie u handlarzy. Po zakupie takiego artefaktu miejsce może zostać uzupełnione, ale dla nowego artefaktu gra ponownie losuje rzadkość pospolitą, niepospolitą lub rzadką. **Nie losuje ponownie kategorii dostępnej wyłącznie u handlarza**. Dlatego nawet dzięki wielokrotnym zakupom z Kurierem nie da się skłonić tego samego handlarza do wyciągania kolejnych specjalnych artefaktów z tej kolejki.

Fałszywy handlarz nie korzysta z worka specjalnych artefaktów handlarza. Uzupełnianie przez Kuriera też nie pobiera z niego kolejnych pozycji. Mimo obu tych efektów początkowy specjalny artefakt każdego zwykłego handlarza nadal odpowiada numerowi wizyty. Inne mechaniki bezpośrednio usuwające artefakty lub zmieniające dopuszczenie do sprzedaży omawiam w [[relic-shop-consumption]]. O osobnym wspólnym worku skrzyń przeczytasz w [[relic-chests]].

## Moje założenia przy wyszukiwaniu

Żeby uwzględnić i fałszywego handlarza, i uzupełnianie towaru, trzeba jeszcze wiedzieć, czy wydarzenie rzeczywiście się pojawiło, czy udało ci się zdobyć Kuriera, co zostało kupione i ile razy uzupełniono ofertę. To wszystko uzasadnione potrzeby graczy, ale obecne wyszukiwanie ofert nie przyjmuje tych informacji jako danych trasy.

Dlatego przy wyszukiwaniu bezbarwnych kart liczymy obecnie **początkowe oferty kolejnych zwykłych handlarzy, bez dodatkowych losowań z Shops pomiędzy nimi.** Przy tym założeniu bezbarwne karty odpowiadają w przewidywalny sposób numerom wizyt. Jeśli podczas wyprawy wystąpią opisane wyżej sytuacje, trzeba ponownie ocenić dalsze wyniki. Artefakty dostępne wyłącznie u handlarzy są zazwyczaj stabilniejsze i właśnie dlatego wydzieliłem je z ogólnej kolejki artefaktów na stronę handlarzy. O tym, gdzie szukać i jak liczyć wizyty, przeczytasz w [[shop]].
