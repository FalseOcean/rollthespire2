# Dükkanda hangi sonuçlar kolay değişir?

Dükkana giriş sayısından yola çıkarak Shops akışını tahmin etmek genellikle Rewards’a göre daha kolaydır. Ancak Shops normal dükkanların ilk stoku oluşturulurken kullanıldığı gibi başka yerlerde de devreye girer. Bu yüzden renksiz kartlar için “istikrarlı biçimde tahmin edilebilir” derken hâlâ bir varsayımım var. Bu dükkanlar arasında Shops akışını fazladan ilerleten bir şey olmamalı.

## Sahte Tüccar henüz bir şey satmadan fiyatlar hesaplanır

Sahte Tüccar’ın altı sahte kalıntısı etkinliğin kendi rastgele sayı akışıyla sahte kalıntılar arasından seçilir. Oyuncunun dükkan kalıntısı torbasından çekilmez. Ancak ürünler oluşturulurken her birinin fiyatındaki değişim için oyuncunun Shops akışı kullanılır.

Bu yüzden Sahte Tüccar’la karşılaşıp hiçbir şey satın almasan bile sonraki normal dükkanlar rastgele sayıları farklı bir noktadan okuyabilir. Önceden tahmin edilen renksiz kartlar da değişebilir. Asıl zor olan bu altı ürünü oluşturmak değil, Sahte Tüccar’ın gerçekten seçeceğin rotada karşına çıkıp çıkmayacağını kanıtlamak. Şu anki dükkan filtresi her seed için bu geçmişi yeniden oluşturmuyor.

## Kurye stok yenilerken Shops akışını ilerletir

{{relic-icon:THE_COURIER}} ile bir ürün aldığında boşalan yuvaya yeni bir ürün gelir. İndirimin kendisi rastgele sayı gerektirmez. Ancak yeni ürünün ne olacağı veya fiyatı yine belirlenmelidir. Renksiz kart dışında bir şey alsan bile stok yenileme Shops akışını ilerleterek sonraki dükkanların renksiz kartlarını etkiler.

Burada “kalıntı yuvasına yeni bir ürün gelmesi” ile “dükkana özel bir kalıntı daha gelmesi” arasındaki fark önemli. Dükkana özel kalıntıyı satın alınca o yuva yeniden dolabilir. Yeni kalıntının nadirliği Yaygın, Az Yaygın ve Nadir arasından yeniden seçilir. **Dükkana özel nadirlik tekrar çekilmez.** Dolayısıyla Kurye varken aynı dükkanda art arda alışveriş yaparak sıradaki dükkana özel kalıntıları çıkaramazsın.

Sahte Tüccar dükkan kalıntısı torbasından çekmez. Kurye de stok yenilerken bu torbadan tekrar çekmez. Bu iki etki devreye girse bile her normal dükkanın ilk özel kalıntısı yine giriş sayısıyla bire bir eşleşir. Kalıntıları doğrudan çıkaran veya satılmaya uygunluğunu değiştiren diğer mekanikler için ayrıca bkz. [[relic-shop-consumption]]. Sandıkların kullandığı ayrı ortak torba için bkz. [[relic-chests]].

## Aramada kullandığım varsayım

Sahte Tüccar’ı ve stok yenilemeyi de hesaba katmak için etkinliğin gerçekten çıkıp çıkmadığını, Kurye’yi alıp almadığını, ne satın aldığını ve stokların kaç kez yenilendiğini bilmemiz gerekir. Bunların hepsi oyuncuların makul istekleri ama şu anki dükkan filtresi bunları rota bilgisi olarak almıyor.

Bu yüzden renksiz kart sorgusu şu varsayımla hesap yapıyor. **Normal dükkanların ilk stokları sırayla oluşturulur ve arada Shops akışından fazladan sayı kullanılmaz.** Bu koşulla renksiz kartlar ve dükkana giriş sayısı arasında istikrarlı bir ilişki vardır. Oynarken yukarıdaki durumlardan biri gerçekleşirse sonrasını yeniden değerlendirmek gerekir. Dükkana özel kalıntılar genellikle daha istikrarlıdır. Onları genel kalıntı sırasından ayırıp dükkan sayfasına koymamın nedeni de bu. Filtrenin yeri ve sıra numaraları için bkz. [[shop]].
