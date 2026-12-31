# Jak handlarz korzysta z kolejek artefaktów?

Zwykły handlarz ma początkowo trzy miejsca na artefakty. Na pierwszych dwóch za pomocą Shops losuje rzadkość pospolitą, niepospolitą lub rzadką. Trzecie jest zarezerwowane dla artefaktu dostępnego wyłącznie u handlarza. Na wszystkie trzy miejsca artefakty pobierane są **z końca** odpowiedniego worka gracza.

## Dwa końce tego samego worka

RT2 domyślnie pokazuje kolejki artefaktów pospolitych, niepospolitych i rzadkich od początku. Jeśli na przykład w worku jest A → B → C → D → E, nagroda pobierana od początku najpierw trafi na A, a handlarz po wylosowaniu tej rzadkości zacznie szukać od E. Oba końce należą do tego samego osobistego worka artefaktów. Skrzynie korzystają z osobnego wspólnego worka, ale artefakt zdobyty wcześniej ze skrzyni zniknie też z twojego osobistego worka. I odwrotnie, artefakt wystawiony wcześniej na półce zostanie usunięty również ze wspólnego worka.

Handlarz pomija artefakty niedopuszczone do sprzedaży. {{relic:LUCKY_FYSH}}, {{relic:AMETHYST_AUBERGINE}}, {{relic:BOWLER_HAT}}, {{relic:OLD_COIN}} i {{relic:THE_COURIER}} nie trafią na półkę, nawet jeśli są na końcu worka. Pierwsze cztery dotyczą zysków w złocie, a Kurier wpływa na zniżki i uzupełnianie towaru.

Kolejka artefaktów dostępnych wyłącznie u handlarza w RT2 jest już ułożona w kierunku pobierania towaru i pomija artefakty niedopuszczone do sprzedaży. Pierwsza pozycja to pierwszy taki artefakt, który może wziąć zwykły handlarz.

## Wizyta i zakup to dwa kroki

Gdy widzisz artefakt na półce, już zniknął z worka. Nawet jeśli od razu wyjdziesz, artefakt nie zostanie na następną nagrodę pobieraną z tego samego worka. Na pierwszych dwóch miejscach rzadkość jest losowa, a o wyborze artefaktu decyduje kolejność w worku. Dopiero po zakupie zdobywasz artefakt i uruchamiasz efekty jego odbioru.

Gdy masz {{relic:THE_COURIER}}, po zakupie artefaktu na jego miejscu pojawi się kolejny. Uzupełnianie też losuje przez Shops rzadkość pospolitą, niepospolitą lub rzadką, a potem pobiera artefakt z końca odpowiedniego worka. Nawet po zakupie specjalnego artefaktu z trzeciego miejsca nowy artefakt będzie losowany z tych trzech kategorii. Wpływ uzupełniania na późniejszy asortyment opisuję w [[shop-stability]].
