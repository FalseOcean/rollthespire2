# Pael — trzy pule i nierówne wagi

Pael oferuje po jednym artefakcie na każdym z trzech miejsc. Pierwszą opcję losuje ze stałej puli, druga zależy od talii i ma przypisane wagi, a trzecia zależy od tego, czy masz już towarzysza z wydarzenia. Poniższe pule i prawdopodobieństwa dotyczą niemodyfikowanej wersji 0.115.0. Opis środowiska znajdziesz w [[default-environment]].

## Pierwsze miejsce — jedna z trzech stałych możliwości

{{relic:PAELS_FLESH}}, {{relic:PAELS_HORN}} i {{relic:PAELS_TEARS}} zawsze biorą udział w losowaniu, po **1/3** szans każdy.

## Drugie miejsce — warunki i wagi

{{relic:PAELS_WING}} i {{relic:PAELS_GROWTH}} zawsze biorą udział w losowaniu. Dwa pozostałe artefakty pojawią się tylko po spełnieniu następujących warunków.

- {{relic:PAELS_CLAW}} — w bieżącej talii są przynajmniej **3 karty Obrony, na które można nałożyć zaklęcie Maź**. Sam znacznik Obrony nie wystarczy. Karta musi też spełniać warunki zaklęcia.
- {{relic:PAELS_TOOTH}} — w bieżącej talii jest przynajmniej **5 kart, które można w zwykły sposób usunąć**.

{{relic:PAELS_WING}} oraz dostępne po spełnieniu warunków {{relic:PAELS_CLAW}} i {{relic:PAELS_TOOTH}} mają po **2 jednostki wagi**, a {{relic:PAELS_GROWTH}} tylko **1**. Szanse tej czwórki są więc nierówne.

| Dostępność dwóch warunkowych artefaktów | {{relic:PAELS_WING}} | {{relic:PAELS_CLAW}} | {{relic:PAELS_TOOTH}} | {{relic:PAELS_GROWTH}} |
| --- | --- | --- | --- | --- |
| Żaden | 2/3 | 0 | 0 | 1/3 |
| Tylko {{relic:PAELS_CLAW}} | 2/5 | 2/5 | 0 | 1/5 |
| Tylko {{relic:PAELS_TOOTH}} | 2/5 | 0 | 2/5 | 1/5 |
| Oba | 2/7 | 2/7 | 2/7 | 1/7 |

Nawet jeśli szukasz wyłącznie artefaktu {{relic:PAELS_WING}}, podaj faktyczną dostępność pozostałych dwóch. Gdy oba trafią do puli, szansa na {{relic:PAELS_WING}} zmieni się z **2/3** na **2/7**.

## Trzecie miejsce — czy masz towarzysza z wydarzenia?

Jeśli nie masz towarzysza z wydarzenia, {{relic:PAELS_EYE}}, {{relic:PAELS_BLOOD}} i {{relic:PAELS_LEGION}} mają po **1/3** szans. Gdy już masz takiego towarzysza, {{relic:PAELS_LEGION}} wypada z puli, a {{relic:PAELS_EYE}} i {{relic:PAELS_BLOOD}} mają po **1/2** szans.

W Zaroślach w pierwszym akcie w wydarzeniu {{event:BYRDONIS_NEST}} możesz zdobyć kartę {{card:BYRDONIS_EGG}}. **Samo jajo w talii już liczy się jako towarzysz z wydarzenia. Nie musi się wykluć.** Dlatego przy spotkaniu z Paelem {{relic:PAELS_LEGION}} będzie już niedostępny. Zdobyty po wykluciu w obozowisku {{relic:BYRDPIP}} też jest towarzyszem z wydarzenia, więc ten stan się utrzyma.

## Podajesz założenia na chwilę spotkania

Celem w RT2 są artefakty, które chcesz zobaczyć w ofercie. Warunki pojawienia się {{relic:PAELS_CLAW}}, {{relic:PAELS_TOOTH}} i {{relic:PAELS_LEGION}} to założenia dotyczące chwili spotkania z Paelem. Zaznaczenie opcji „Dostępne” określa faktyczny skład puli, bez wymogu wylosowania danego artefaktu. Nawet jeśli nie szukasz artefaktu {{relic:PAELS_LEGION}}, musisz uwzględnić posiadanie jaja w tym założeniu. Różnicę między celem i założeniem opisuję w [[ancient]], a wspólną zasadę losowania w [[why-predictable]].
