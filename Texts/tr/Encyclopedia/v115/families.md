# Ailelerle ilişkili hesapları bir araya getirmek

Uzun vadede hedefim, oyuncuların bir seed için tarif edebildiği her isteği verimli, doğru ve kullanımı kolay bir şekilde arayabilmelerini sağlamak. Bunun için bu istekleri olabildiğince açık koşullara dönüştürüp yüksek hızda çalışabilen filtreleme işlemlerine derlemeye çalışıyorum. Bu hedef, oyun mekaniklerini ve oyuncuların ihtiyaçlarını uzun süre takip etmeyi, sürekli bakım yapmayı, eksikleri gidermeyi ve performansı iyileştirmeyi gerektiriyor. Aileler de bu hesapları düzenleyip hedefimize adım adım yaklaşmanın yollarından biri.

## Tek bir seed için pek çok farklı soru

Bir oyuncu oyunun başında belli bir kalıntı almak, ilk birkaç savaşta belirli kartlarla karşılaşmak, bir etkinlikten istediği sonucu elde etmek ve bunların yanında kendine uygun bir harita da bulmak isteyebilir. Bu koşullar bir araya geldiğinde bir seed arama isteği oluşturur.

Arama aracı bu soruları cevaplamak için gereken rastgele işlemleri seed’den hareketle yeniden oluşturur. Bazı sonuçlar için tek çekiliş yeter. Bazıları için art arda birkaç ödül oluşturmak, bazıları için de karıştırmak veya adayları tek tek taramak gerekir. Haritada ayrıca yolları oluşturup düzenlemek gerekir. Bunların hesaplanma biçimleri ve maliyetleri farklıdır.

Bu işlerin bazıları birbirine sıkı sıkıya bağlıdır. Ön koşullar birlikte hazırlanabilir, rastgele sayı akışı kaldığı yerden ilerletilebilir ve tek bir hesapla birkaç hedef kontrol edilebilir. Aralarında böyle bir bağ olan gözlemleri ve hesapları birlikte işlemek için bir ailede topluyorum.

Aileleri ayırırken ortak varsayımları, rastgele sayı kullanımını, hesap maliyetini ve işlemlerin oyunda gerçekte ne anlama geldiğini dikkate alıyorum. Bu yüzden arayüzdeki bölümlerle ailelerin bire bir örtüşmesi gerekmez. Örneğin Neow’un ne sunacağı, Kapsül’den ne çıkacağı ve birkaç kaynaktaki dönüştürmelerin toplamda ne vereceği farklı ailelere düşebilir. Dükkan kalıntılarıyla diğer kalıntı torbalarına ilişkin kontroller ise kalıntı ailesinde birlikte yapılabilir.

## Nereyi iyileştireceğimizi netleştirmek

Aileler performans çalışmalarını düzenlemek için de basit ve açık bir yol sunuyor. Tek bir ailenin yapması gereken işleri inceleyip iyileştirmeleri o ailenin içinde planlayabilir ve uygulayabiliriz.

Hangi ön koşulları önceden hazırlayabiliriz? Hangi rastgele hesapların tekrarını azaltabiliriz? Hangi adayları daha erken eleyebiliriz? Aynı işi CPU veya GPU üzerinde en iyi nasıl çalıştırabiliriz? Artık bu soruları belirli bir iş için sorabiliriz.

Böylece bir ailenin hangi hesaplardan kurtulduğunu, ne kadar hızlandığını ve iyileştirmenin ne kazandırdığını görmek kolaylaşır. Aynı hesabı kullanan farklı filtre kombinasyonları da bu değişiklikten yararlanabilir. Aile daha ekonomik hâle geldiğinde yeni avantajını yürütme sırasına yansıtıp gelecekteki aramalarda da kullanabiliriz.

Bu sayede uzun vadeli iyileştirmeleri belirgin iş birimleri üzerinden sürdürebiliriz. Koşullar ne kadar karmaşık olursa olsun önce ilgili aileye dönüp hesabın gerçekte neye ihtiyaç duyduğuna ve nerede iyileştirme yapmaya değeceğine bakabiliriz.

## Bilinen istekleri baştan paylaşmak, her seed’in hesaplarını olabildiğince bağımsız tutmak

Elbette ailelerin sonuçları birbiriyle ilişkili olabilir. Başlangıçta Dua Çarkı almak sonraki savaş ödüllerini değiştirir. Kapsül’den çıkan kalıntılar da sonraki hesapları etkileyebilir.

Oyuncu başlangıçta Dua Çarkı’nı gerçekten almayı açıkça şart koştuysa bu varsayımı aramaya başlamadan biliyoruz. Savaş ödülleri ailesi hesabını doğrudan Dua Çarkı varmış gibi hazırlayabilir. Neow ailesi ise bu seed’in başlangıç koşulunu gerçekten karşılayıp karşılamadığını kontrol eder. Her ikisi de kendi işlemlerinin gerektirdiği rastgele sayı akışlarını yine doğru şekilde ilerletmelidir.

Böylece girdileri hazırlarken isteğin tamamını görebilir, her seed’i işlerken hesapları olabildiğince bağımsız tutabiliriz. Her aile aynı seed’den ve hazırlanmış ön koşullardan hareketle ihtiyaç duyduğu durumu yeniden oluşturur. Normal aileler birbirlerine esas olarak elemeyi geçen seed’lerin kimliklerini iletir.

Bu da işlemlerin sırasını değiştirmemize imkân verir. Savaş ödülü hesabı “Dua Çarkı alınmalı” varsayımını zaten bildiğinden sırf bu bilgiyi edinmek için her seed’de Neow ailesinin işini bitirmesini beklemek zorunda kalmaz. Sonunda yine aynı seed’in, birbiriyle uyumlu tek bir seçim dizisiyle tüm isteği karşılaması gerekir.

## Kapsül’ün içeriğini ne kadar hesaplamak gerekir?

Başlangıçta bir Kapsül almak istediğini söyleyip içinden çıkacak kalıntı konusunda hiçbir tercihte bulunmayabilirsin. Ardından savaş ödüllerini de filtreleyeceksek bu seed’de Kapsül’ün gerçekte ne verdiğine bakmamız gerekir. Tek oyunculu aramada Dua Çarkı’nı koşullarına yazmasan bile onu gerçekten alman ödül grubu sayısını değiştirir. Hangi bilgiyi sonraki hesaba taşımamız gerektiği, daha sonraki koşulların ne sorduğuna bağlıdır. Bkz. [[combat-rarity-relics|Nadir kartlar ve ödülleri etkileyen kalıntılar]].

Bir ailenin önceki eylemleri yeniden hesaplamasının nedeni de bu. Belli bir ödülü almak birkaç hesabı birbirine bağlayabilir. Bazen yalnızca rastgele sayı akışının kaç adım ilerlediğini bilmek yeterlidir. Bazen de sırada hangi sonucu kullanacağını anlayabilmek için tüm seçenekleri oluşturmak gerekir. Açıkça belirttiğin koşulları bu hesapları önceden hazırlamakta kullanabiliriz.

## Önce hangi kontrol yapılmalı? Maliyet ve eleme gücü

Bu aileler sayesinde her seed aşama aşama filtrelenir. Koşullara uymadığı kesinleşen adaylar olabildiğince erken elenir. Sonraki aileler yalnızca geriye kalanlarla çalışır.

Ama çok sayıda adayı eleyen bir filtreye her zaman öncelik vermek gerekmez. Diyelim ki A, bir seed’i kontrol etmek için 1 birim hesap harcıyor ve adayların onda dokuzunu eliyor. B ise 10 birim harcayıp yüzde doksan dokuzunu eliyor. İki kontrolün birbirinden bağımsız ve tek işlem maliyetlerinin kabaca sabit olduğu basit bir durumda önce ucuz A ile adayların çoğunu eleyip sonra küçük bir kısmı B’ye bırakmak daha ekonomik olur.

Bu ilişkiyi şöyle yazabiliriz.

```text
c = Bir aşamada tek girdiyi işlemenin hesap maliyeti
s = Kalanların oranı
1-s = Elenenlerin oranı

Aday başına eleme maliyeti = c / (1-s)
```

Bu değer ne kadar küçükse bir adayı elemek için o kadar az hesap gerekeceğini tahmin ederiz ve o kontrole öncelik vermek o kadar mantıklı olur. Planlayıcı (Planner) bu bilgileri kullanarak sırayı adım adım belirleyebilir. Karmaşık koşullar ve tek tek hesapların iyileştirilmesi ise daha çok ailelerin içinde kalır.

Gerçek yürütmede daha önce geçilmiş koşulları, tüm girdilerle seyrek kalan adaylar arasındaki farkı ve mevcut birleşik uygulamaların sınırlarını da hesaba katmak gerekir. Bu basit model makul ve yeterli bir sıra bulmaya yarar. Birbiriyle ilişkili her koşul grubunda ve her cihazda mümkün olan en iyi sırayı bulmayı garanti etmez.

## Tahminler ve doğrulama gerçek aramaya hizmet etmeli

Ailelerin maliyetini belirlemenin ilk amacı aramaya yardım etmek olmalı. Verimli hesaplar uygun sırayı alabilmeli, yeni iyileştirmelerden vakit kaybetmeden yararlanabilmeliyiz. Bir dayanağı olan kaba tahminler kullanabiliriz. Sırf bir maliyet verisi eksik diye çalışabilecek bir arama engellenmemeli.

Koşulların gerçekleşme olasılığı, bir aileden geçen adayların oranı ve tahmini kalan süre (ETA) farklı amaçlara hizmet eder. Tüm isteğin ne kadar nadir olduğu ile bir ailenin erkenden kaç adayı eleyebildiği aynı şey olmayabilir. Daha ne kadar bekleneceği ise seçilmiş yürütme planına göre değerlendirilmelidir. ETA’yı iyileştirmeye devam edebiliriz ama her şeyden önce sana fikir vermek içindir. Onu biraz daha hassas yapmak uğruna her koşul ve ayar kombinasyonunun önceden ayrı ayrı maliyetlendirilmesini zorunlu tutmamalıyız.

Ailelerin hızlı filtrelerinden geçen seed’lerin tüm isteğe ve belirtilen varsayımlara göre son bir değerlendirmeden geçmesi gerekir. Yalnızca tüm şartları karşıladığı doğrulanabilen sonuçlar “Doğrulandı” olarak işaretlenir. Doğrulanmamış adaylar kendi durumlarını korur. [[map-generation|Kayıplı hızlı harita filtresini]] kendin açarsan arada bazı seed’ler gözden kaçabilir. Kalan seed’ler her zamanki gibi tamamlanmış haritayla kontrol edilir.

Aileler hem hesaplamaları hem de iyileştirmeleri sürdürebileceğimiz birimler veriyor ve bu tercihleri açıkça ifade etmemize yardımcı oluyor. Oyun mekanikleri ve oyuncuların istekleri arttıkça bu birimlerdeki eksikleri tamamlayıp onları geliştirmeyi sürdüreceğim. Böylece daha fazla istek, zamanla gerçekten kullanışlı bir arama koşuluna dönüşebilecek.
