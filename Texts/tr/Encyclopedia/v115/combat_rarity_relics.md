# Savaş ödüllerinde Nadir kartlar ve ödülleri değiştiren kalıntılar

İlk birkaç normal savaşta Nadir kart görmek neden bu kadar zor? Dua Çarkı’nı alınca sonraki ödüller neden değişiyor? Oyun normal ödül olarak her kart oluşturduğunda o kartın nadirliğini bir sonraki kartın olasılık hesabına katar.

## Nadirlik düzeltmesi

| Parametre | A0–A6 | A7+ |
| --- | --- | --- |
| Normal savaşta temel Nadir kart olasılığı | %3 | %1,49 |
| Nadir olmayan her kartın düzeltmeye katkısı | +1 yüzde puanı | +0,5 yüzde puanı |
| Başlangıçta ve Nadir karttan sonra dönülen değer | -%5 | -%5 |
| Düzeltmenin üst sınırı | +%40 | +%40 |

Normal kart ödüllerinde önce nadirlik belirlenir, ardından kart seçilir. Nadir kart olasılığı temel değerle mevcut düzeltmenin toplamıdır. Örneğin A0’da düzeltme henüz sıfırlanmışken %3’e -%5 eklediğinde sonuç sıfırın bile altındadır. Üç kartlık normal ödül grubunun hiçbir kartı Nadir olamaz. Nadir olmayan her kart oluşturulduğunda düzeltme 1 yüzde puanı artar. Üç karttan sonra sıradaki kartın Nadir olma olasılığı %1’dir. Bir grubun ilk kartı Nadir çıkarsa sonraki iki kart için hemen sıfırlanmış düzeltme kullanılır. O grubu atlayıp hiç kart almasan da bu böyledir.

Boss ödüllerinin kendi kuralları var. Savaş sonunda kart ödülü veren Boss’lar doğrudan Nadir kart verir ve düzeltmeyi -%5’e döndürür.

## {{relic-icon:PRAYER_WHEEL}} ve Dayanıklı Şeker

{{relic:PRAYER_WHEEL}} normal düşmanlarla savaştıktan sonra ödül olarak üç kartlık tam bir grup daha verir. Bu ek grup normal savaş kurallarını izler, Rewards akışını kaldığı yerden kullanır ve nadirlik düzeltmesini okuyup güncellemeyi sürdürür.

{{relic-icon:LASTING_CANDY}} tetiklendiğinde kart ödülüne bir Güç kartı daha ekler. Böylece üç kart dört olur. Normal savaşta bu kart doğrudan temel Nadir kart olasılığını kullanır. Bu oran A0–A6 için %3, A7+ için %1,49’dur. Normal üç kartın henüz Nadir olamadığı bir anda Şeker’in verdiği Güç kartı yine de Nadir çıkabilir. Bu kart Rewards kullanır fakat hangi nadirlikte çıkarsa çıksın normal nadirlik düzeltmesini değiştirmez.

{{relic:WING_CHARM}} ise ödüldeki Hızlı büyüsüne uygun kartlardan birini seçip büyüler. Uygun kart varsa bu seçim kişisel Rewards akışını kullanır ve sonraki ödüller yeni noktadan devam eder.

## {{relic-icon:WHITE_BEAST_STATUE}} ve iksir olasılığı

Normal savaşlarda iksir düşme olasılığı %40’tan başlar. İlk savaşta iksir çıkmazsa bir sonraki olasılık %50 olur. Çıkarsa %30’a iner. Sonraki her kontrolde de iksir çıkmazsa olasılık 10 yüzde puanı artar, çıkarsa aynı miktarda azalır.

{{relic:WHITE_BEAST_STATUE}} doğrudan iksir ödülü verir. İksir düşüp düşmeyeceği kontrol edilmez ve eski düşme olasılığı korunur. Ardından yine iksirin nadirliği ve hangi iksir olduğu belirlenir.

## RT2 hangi etkileri aramaya dahil ediyor?

Önce o Neow başlangıcında gerçekte ne aldığına bak. Örneğin {{relic-icon:SMALL_CAPSULE}} içinden {{relic:PRAYER_WHEEL}} çıkmış olabilir. {{relic-icon:NEOWS_BONES}} ile {{relic-icon:LARGE_CAPSULE}} alıp içinden {{relic:LASTING_CANDY}} çekmiş olabilirsin. Ya da bir Kapsül’den {{relic:WHITE_BEAST_STATUE}} çıkmış olabilir.

Seed araması, başlangıçta gerçekten aldığın kalıntıların sende oldukları sürece geçerli olan ve modelde yer alan etkilerini ödül dizisine katar. Örneğin tek oyunculu aramada Kapsül’ün içeriğini belirtmesen bile gerçekten Dua Çarkı çıktıysa onun verdiği fazladan kart grubu da hesaplanır. Başlangıcın ödüllere etkisi belirlenemiyorsa ilgili sonuçlar doğrulanmamış olarak kalır. Kalıntıyı aldığın anda tetiklenen etkiler için ayrıca bkz. [[neow-capsule]].

Sadece Dua Çarkı’nın ilerideki kalıntı sırasında bulunmasını şart koştuysan bu, onu daha sonra elde etme fırsatıyla ilgilidir. İlk birkaç savaşın ödülleri yine başlangıçta gerçekten sahip olduğun kalıntılara göre hesaplanır.

## {{card:THE_HUNT}} için gereken savaş koşulları

{{card:THE_HUNT}} ile bir düşmanı öldürüp etkisini tetiklediğinde de üç kartlık bir grup eklenir. Bu grubun oluşturulma kuralları belli. Ancak etkinin tetiklenmesi savaşta kartı çekmene, oynamana ve onunla bir düşmanı öldürmene bağlı. RT2’nin savaş ödülü filtresi bu ek ödülün henüz çıkmadığını varsayarak hesap yapar.
