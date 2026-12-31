# Pael’in üç aday havuzu ve eşit olmayan ağırlıkları

Pael üç yuvadan birer kalıntı sunar. İlk seçenek sabit bir havuzdan çekilir. İkincisi destene bağlıdır ve adayların farklı ağırlıkları vardır. Üçüncüsü ise bir etkinlikten hayvan dost edinip edinmediğine bağlıdır. Aşağıdaki havuzlar ve olasılıklar modsuz 0.115.0’a dayanır. Ortam için bkz. [[default-environment]].

## Birinci yuvada üç sabit adaydan biri

{{relic:PAELS_FLESH}}, {{relic:PAELS_HORN}} ve {{relic:PAELS_TEARS}} her zaman havuzdadır. Her birinin olasılığı **1/3**.

## İkinci yuvanın koşulları ve ağırlıkları

{{relic:PAELS_WING}} ve {{relic:PAELS_GROWTH}} her zaman havuzdadır. Diğer iki kalıntı ancak şu koşullar karşılanırsa çıkabilir.

- {{relic:PAELS_CLAW}} için mevcut destende **Vıcık Vıcık büyüsü uygulanabilen en az 3 Savunma kartı** olmalı. Savunma etiketinin bulunması tek başına yetmez, kartın büyüleme kurallarına da uyması gerekir.
- {{relic:PAELS_TOOTH}} için mevcut destende **normal şekilde çıkarılabilecek en az 5 kart** olmalı.

{{relic:PAELS_WING}} ile koşullarını karşıladığın {{relic:PAELS_CLAW}} ve {{relic:PAELS_TOOTH}} kalıntılarının her birinin ağırlığı **2 birim**, {{relic:PAELS_GROWTH}} içinse yalnızca **1 birim**. Dolayısıyla dördünün çıkma olasılığı eşit değildir.

| Koşullu iki kalıntının durumu | {{relic:PAELS_WING}} | {{relic:PAELS_CLAW}} | {{relic:PAELS_TOOTH}} | {{relic:PAELS_GROWTH}} |
| --- | --- | --- | --- | --- |
| İkisi de kullanılamaz | 2/3 | 0 | 0 | 1/3 |
| Yalnızca {{relic:PAELS_CLAW}} kullanılabilir | 2/5 | 2/5 | 0 | 1/5 |
| Yalnızca {{relic:PAELS_TOOTH}} kullanılabilir | 2/5 | 0 | 2/5 | 1/5 |
| İkisi de kullanılabilir | 2/7 | 2/7 | 2/7 | 1/7 |

Yalnızca {{relic:PAELS_WING}} arıyorsan bile diğer iki kalıntının koşullarını gerçekten karşılayıp karşılamadığını girmen gerekir. İkisi de havuza girince {{relic:PAELS_WING}} çıkma olasılığı **2/3**’ten **2/7**’ye düşer.

## Üçüncü yuva için bir etkinlikten hayvan dost edindin mi?

Bir etkinlikten hayvan dost edinmediysen {{relic:PAELS_EYE}}, {{relic:PAELS_BLOOD}} ve {{relic:PAELS_LEGION}} için olasılık ayrı ayrı **1/3**. Zaten bir hayvan dostun varsa {{relic:PAELS_LEGION}} havuza girmez ve {{relic:PAELS_EYE}} ile {{relic:PAELS_BLOOD}} için olasılık ayrı ayrı **1/2** olur.

İlk sahne Aşırı Yeşerme’de {{event:BYRDONIS_NEST}} etkinliğinden {{card:BYRDONIS_EGG}} alabilirsin. **Yumurta destende durduğu sürece etkinlikten edinilmiş bir hayvan dost sayılır. Yumurtadan çıkması gerekmez.** Bu yüzden Pael’e vardığında {{relic:PAELS_LEGION}} artık kullanılamaz. Dinlenme yerinde yumurtadan çıkan {{relic:BYRDPIP}} da etkinlikten edinilmiş bir hayvan dosttur. Dolayısıyla durum değişmez.

## Varıştaki koşulları belirt

RT2’de hedefin hangi kalıntıların sunulmasını istediğindir. {{relic:PAELS_CLAW}}, {{relic:PAELS_TOOTH}} ve {{relic:PAELS_LEGION}} için gereken koşullarsa Pael’e vardığında içinde bulunacağın durumu anlatır. “Kullanılabilir” seçeneğini işaretleyerek gerçek aday havuzunu belirlersin. O kalıntının çekilmesini şart koşmuş olmazsın. {{relic:PAELS_LEGION}} aramıyorsan bile yumurtaya sahip olduğunu hesaba katmalısın. Hedeflerle varsayımlar arasındaki fark için bkz. [[ancient]], rastgeleliğin genel ilkeleri için bkz. [[why-predictable]].
