# Harita rotalarında tek bir yol yeterli mi, yoksa tüm yollar mı önemli?

“Bana 5 Elitle dövüşebileceğim bir rota bul” ile “Hangi yoldan gidersem gideyim en fazla 1 dinlenme yerinden ve 3 Elitten geçeyim” iki farklı istek. İlkinde bir yol bulmak yeterli, ikincisinde her yolu kontrol etmek gerekir. Burada başlangıçtan Boss’a kadar uzanan tam rotaları sayıyoruz. 5 Elit yol boyunca dağılmış olabilir.

## En düşük değer, en yüksek değer ve karşılaştırmanın yönü

**Garanti edilen sayı (Guaranteed)** tüm tam rotalardaki en düşük değer, **ulaşılabilir en yüksek sayı (Reachable Max)** ise en yüksek değerdir. Tek bir rotanın mı yoksa tüm rotaların mı koşulu karşılaması gerektiği, bu değerlerle “en az” veya “en fazla” ifadelerini birleştirdiğinde belli olur.

| Koşul | Anlamı |
| --- | --- |
| `Garanti edilen sayı ≥ K` | Her rota belirtilen türde en az K düğümden geçer |
| `Garanti edilen sayı ≤ K` | Belirtilen türde en fazla K düğümden geçen bir rota vardır |
| `Ulaşılabilir en yüksek sayı ≥ K` | Belirtilen türde en az K düğümden geçen bir rota vardır |
| `Ulaşılabilir en yüksek sayı ≤ K` | Her rota belirtilen türde en fazla K düğümden geçer |

5 Elitlik bir rota için “Ulaşılabilir en yüksek Elit sayısı en az 5” koşulunu kullanabilirsin. Her yolun en fazla 1 dinlenme yerinden ve 3 Elitten geçmesini istiyorsan ulaşılabilir en yüksek sayıları sırasıyla en fazla 1 ve en fazla 3 olarak ayarla.

Günlük modda her sahnede bir rota hedefi belirleyerek en az kaç Elit, dinlenme yeri veya soru işareti istediğini seçebilirsin. “Üç sahnenin toplamı” aynı seed’de aynı tür düğüm için üç sahnenin ulaşılabilir en yüksek sayılarını toplar. Bu hedefi sahne başına koyduğun hedeflerle birlikte kullanabilirsin.

## Birkaç oda türü aynı rota üzerinde olmalıysa

Bir haritada bir rota 5 Elitten, başka bir rota 4 dinlenme yerinden geçebilir. İki türün de ulaşılabilir en yüksek sayısı hedefine uysa bile bu odalardan birlikte geçip geçemeyeceğine bakmak gerekir. Hepsini aynı yolda toplamak istiyorsan bir sahne seçip “Gelişmiş çizim”i aç. O sahnenin rota hedefi olarak gruplara ayırdığın çizim kullanılır. Harita özelliklerini de birlikte filtreleyebilirsin.

Diyelim ki bir dükkana uğrayıp iki Elitle dövüştükten sonra dinlenme yerine gitmek istiyorum. Ama dükkana Elitlerden önce mi sonra mı gittiğim önemli değil. Dükkanı ve iki Elit düğümünü sürükleyip ekle, etraflarına bir kutu çizerek grupla. Sonra arkalarına tek başına bir dinlenme yeri koy. Dinlenme yerinin ikinci gruba sayılması için önce ilk gruptaki üç odadan da geçmiş olmalısın. Araya normal savaşlar, soru işaretleri gibi başka odalar girebilir. İki Elit için iki ayrı düğüm gerekir. Başlangıçtaki sabit normal savaş ve Boss öncesindeki sabit dinlenme yeri elle çizdiğin düğümlerin yerine geçmez. Sandıklar sıralamada dikkate alınmaz. Bir eşleşme bulduğunda sonuçtan bu koşullara uyan bir rotaya bakabilirsin.

## Başlangıçta kaçınılmaz normal savaşlar

Bu özellik başlangıçta kaç normal savaşa art arda girmek zorunda olduğunu sayar. Değer 6 ise başlangıçta hangi kolu seçersen seç önce altı normal savaş odasından geçeceksin demektir. Rotada ilk kez farklı türde bir oda çıktığında bu savaş dizisi sona erer.
