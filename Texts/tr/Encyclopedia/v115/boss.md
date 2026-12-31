# Boss’lar ve sahne çeşitleri

> Mekanikler Slay the Spire 2 Beta 0.115.0 sürümüne dayanır.

RT2 ile ilk sahnenin çeşidini, her sahnenin Boss’unu ve A10’da son sahnedeki Çifte Boss’un kimlerden oluşup hangi sırayla geleceğini filtreleyebilirsin. Bunlar oyunun başında belirlenir. Öğrenmek için Boss odasına kadar gitmen gerekmez.

## Sahne çeşitleri ve keşif kaydı

| Sıra | Sahne çeşidi |
| --- | --- |
| İlk sahne | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| İkinci sahne | {{act:HIVE}} |
| Üçüncü sahne | {{act:GLORY}} |

0.115.0’da yalnızca ilk sahnenin rastgele seçilen farklı çeşitleri vardır. Her çeşidin kendine özgü düşmanları, etkinlikleri, Boss’ları ve diğer dünya içerikleri bulunur.

Oyun önce kilidi açılmış ilk sahne adaylarını belirler. Tüm kilitler açıksa ve ikisini de keşfettiysen {{act:OVERGROWTH}} ile {{act:UNDERDOCKS}} için olasılık ayrı ayrı 1/2’dir.

Tek oyunculu oyunda kilidini açtığın ama henüz keşfetmediğin, varsayılandan farklı sahnelere öncelik verilir. Bu yüzden {{act:UNDERDOCKS}} kilidini yeni açtıysan oyun doğrudan onu seçebilir. Keşfedildiği kayda geçtikten sonra normal rastgele seçime dönülür. Başlangıç ayarlarında ilk sahneyi belirttiysen o seçim kullanılır.

## Her sahne çeşidinin Boss havuzu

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

Normalde her sahnede ilgili havuzdaki üç Boss’tan biri seçilir. Her birinin olasılığı 1/3’tür. {{encounter:WATERFALL_GIANT_BOSS}} yalnızca {{act:UNDERDOCKS}} sahnesine aittir, {{act:OVERGROWTH}} ile eşleştirilemez.

Boss seçimi, etkinliklerin, normal karşılaşmaların ve Elitlerin de kullandığı, sürekli ilerleyen ortak dünya akışından yararlanır. Sahne çeşidi değiştiğinde hem aday havuzu hem de dünya oluşturmanın önceki adımları değişir. RT2 önce hangi sahnenin seçildiğini belirler, sonra o sahnenin dünya oluşturma adımlarını izleyerek Boss’un kim olduğunu bulur.

## A10’da Çifte Boss

A10’un son sahnesinde önce ilk Boss normal şekilde seçilir. İkinci Boss kalan ikisi arasından seçilir. Aynı Boss iki kez gelmez.

Örneğin {{act:GLORY}} sahnesinde {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} sırasının temel olasılığı **1/3 × 1/2 = 1/6**. Sıra önemlidir. RT2’de ilk ve ikinci Boss’u ayrı ayrı belirtebilir, Boss koşullarını sahne çeşidiyle birlikte de filtreleyebilirsin.

## İlk güçlü düşman kaçıncı savaşta çıkar?

Seed analizinde normal savaşların ve Elitlerin sırasına ayrı ayrı bakabilirsin. Normal savaşların başında bir süre zayıf düşmanlar gelir. {{act:UNDERDOCKS}} sahnesinde ilk güçlü düşman normal savaş sırasının dördüncü yuvasında, {{act:HIVE}} sahnesinde ise üçüncü yuvasındadır. Soru işaretinden normal savaş çıkması da sırayı bir yuva ilerletir. Yol boyunca düşmanlardan kaçarsan sıranın sonlarına doğru yer alan bazı gruplarla tüm sahne boyunca hiç karşılaşmayabilirsin.
