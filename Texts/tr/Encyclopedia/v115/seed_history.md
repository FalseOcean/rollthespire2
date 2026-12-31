# Seed’ler, aslında ne arıyoruz?

Günlük konuşmada “bir seed” dediğimizde karşımıza genellikle şuna benzer

> [[seed:001W48N6QUWB]]

bir karakter dizisi çıkar.

İnsan kolayca şöyle düşünmeye başlıyor.

> Farklı bir metin, farklı bir oyun demektir.
> Birkaç metin daha denesem mutlaka daha fazla sonuç bulurum.

Ama gerçekten bir seed arama aracı yapmaya başladığında işin bundan biraz daha tuhaf olduğunu fark ediyorsun.

## Bir seed ne kadar büyük?

STS2 varsayılan olarak **12 karakterli** Seed’ler üretir. RT2’deki doğal Seed’ler de aynı kurallara uyar.

Her konum için **34 standart karakterden** biri seçilir. Oyuncular seed’i kopyalarken

> `O` ile `0`, `I` ile `1`

gibi karakterleri karıştırmasın diye oyun girdiğin metni büyük harfe çevirir, `O` yerine `0`, `I` yerine `1` koyar ve baştaki ve sondaki boşlukları siler.

Ancak **oyunun varsayılan olarak ürettiği biçim, kabul ettiği tüm giriş biçimlerini kapsamaz**. Özel seed alanına farklı uzunlukta metin de yazabilirsin. Girebileceğin metin 12 karakterle sınırlı değildir.

Yalnızca bu 12 karakteri sayarsak olası metin sayısı

> **34¹² ≈ 2,386 × 10¹⁸**

yani yaklaşık

> **2,38 kentilyon farklı karakter dizisi.**

Bu bile muazzam bir sayı. Bu sayıyla biçimin izin verdiği kombinasyonları kastediyorum. Oyun otomatik üretim sırasında ayrıca uygunsuz sözcükleri filtreliyor.

Ama oyun her rastgele sonucu üretmek için bu 12 karakteri doğrudan kullanmıyor.

Arada bir adım daha var.

## Seed’in ardında bir de hash var

Oyun standart hâle getirdiği seed metnini bir hash işlevinden geçirerek içeride kullanacağı sayısal bir değere dönüştürür.

Normal seed’ler için xxHash64 kullanılarak **64 bitlik** bir kök değer elde edilir.

Bu da içeride kullanılabilecek kök değerlerin sayısının

> **2⁶⁴ ≈ 1,845 × 10¹⁹**

olduğu anlamına gelir.

Burada çok ilginç bir ilişki var.

> **64 bitlik kök değer uzayı aslında standart 12 karakterli seed’lerin metin uzayından daha büyük.**

`34¹²`, `2⁶⁴` değerinin yalnızca yaklaşık **%12,94**’ü. Her standart karakter dizisi farklı bir kök değere karşılık gelse bile en fazla bu kadarını kapsayabiliriz. Hash çakışmaları varsa gerçekte kapsadığımız kısım daha da küçük olur.

Dolayısıyla olası her 64 bitlik kök değerin karşılığı olan standart bir 12 karakterli seed yoktur.

Başka bir deyişle,

> **Oyunun içinde standart seed metinlerinin uzayından daha büyük bir “rastgele başlangıç noktaları evreni” var. Bu standart biçimle onun yalnızca bir bölümüne ulaşabiliyoruz.**

Bu, oyunun özel seed alanına girebileceğin bütün metinlerin de yalnızca bu %12,94’e erişebildiği anlamına gelmez. Ama pek çok kök değerin karşılığı olan standart bir 12 karakterli seed bulunmadığını sırf iki uzayın büyüklüğünden bile anlayabiliriz.

RT2 Seed metninden kök değeri hesaplayabilir. Önce koşullara uyan bir kök değer bulup sonra oyuna girebileceğin bir metin de arayabilir.

Diyelim ki Neow’dan aldığım Yeni Yaprak ile Ateşi Körükle elde etmek istiyorum. Her Seed’i deneyebilirim. Ya da ilk dönüşümde Ateşi Körükle çıkan oyunları seçer, ardından Neow’un Yeni Yaprak sunup sunmadığına ve diğer koşulların sağlanıp sağlanmadığına bakarım.

Doğal Seed’ler için oyunun rastgele üretebileceği 12 karakterli bir yazım bulmak gerekir. Uzman modunda [[searching|genişletilmiş Seed’ler]] daha uzun yazımlara izin verir. Böylece önceden erişemediğin oyunları da oynayabilirsin.

Yine de farklı metinlerden aynı hash çıkabilir. Sürüm, ayarlar ve ilgili eylemler aynıysa bu metinler aynı rastgele başlangıç noktasından yola çıkarak ilgili işlemlerde aynı sonuçları verebilir. Rastgele sayı akışlarının durumu ile eylemlerin ilişkisi için [[why-predictable]] yazısıyla devam edebilirsin.

## Arama aracı tam olarak ne yapıyor?

Tüm seed metinlerinin oluşturduğu uzayı yıldızlarla dolu bir gökyüzü gibi düşünmeyi çok seviyorum.

Girebildiğimiz her seed bir yıldız. Bazı yıldızların adları farklı ama bizi aynı başlangıç noktasına götürebilirler.

Çoğu zaman asıl merak ettiğimiz soru şu değildir.

> “Bu gezegendeki her şeyin tam dökümü nedir?”

Yalnızca bir isteğimiz vardır.

> “Bu gökyüzünde belli bir özelliği olan yıldızları bulmama yardım et.”

İşte **filtre** bunu yapar.

Örneğin şöyle isteklerin olabilir.

> Başlangıçta Neow’dan belirli bir kalıntı almalıyım.
> {{relic:NEOWS_BONES}} içinden belli iki kalıntı çıkmalı.
> {{relic:LEAFY_POULTICE}} ile dönüştürünce belirli bir kart gelmeli.
> İlk sahnenin Boss’u belli biri olmalı.

Filtre sırayla seed’leri alır, rastgele sayı akışlarının yalnızca koşulun gerçekten ihtiyaç duyduğu kısmını yeniden oluşturur ve sorar.

> **Koşulu karşılıyor mu?**

Karşılamadığı kesinse hemen diğerine geçer. Henüz emin olamadıklarını sonraki doğrulamaya bırakır.

Çok karmaşık görünen bazı koşulları aslında çok hızlı filtreleyebilmemizin nedeni de bu.

Örneğin,

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → belirli bir dönüştürme sonucu

oyuncu açısından epey uzun bir koşul zinciridir.

Ama tüm bunlar çok erken gerçekleşir ve yeniden oluşturmamız gereken rastgele işlem geçmişi çok kısadır. Seçenekler ve dönüştürme varsayımları için [[neow-offer]] ve [[neow-transform]] yazılarına bakabilirsin.

Bilgisayar bu yıldıza doğru düzgün “iniş” bile yapmadan aradığımız yıldız olup olmadığını çoktan biliyor.

## Tahmin aracı başka bir iş yapar

Tahmin aracının elinde

> **çoktan belirlenmiş bir seed vardır.**

Artık sorduğumuz soru

> “Şartları karşılıyor mu?”

değildir. Bu kez şunu sormaya başlarız.

> “Bu seed’in içinde neler var?”

Filtre gökyüzünde yıldız arıyorsa tahmin aracının yaptığı daha çok

> **o yıldıza gerçekten inip keşfe çıkmaya benzer.**

Yeni indiğimizde pek çok şeyi görmek çok kolaydır.

Mesela,

> Neow neler sunuyor?
> Boss kim?
> Başlangıçta kalıntı torbaları hangi sırada?
> Harita neye benziyor?

Bunlar oyunun başında büyük ölçüde bellidir. Tahmin etmek için pek ileri gitmek gerekmez.

Ama bir adım daha atıp

> **İlk sahnenin Boss’unu yendiğimde ödül olarak hangi altın kartlar çıkacak?**

diye sorarsan iş tamamen değişir.

Çünkü bu ödülü öğrenmek için yalnızca

> Seed + Boss

bilgisi yetmez.

Boss’a varana kadar oyuncu pek çok savaş ödülüyle karşılaşmış olabilir. Bu ödüller ilgili Rewards akışını sürekli ilerletir. Boss’un standart altın kart ödülünde Nadir kart olasılığı sabittir. Normal ödüllerde biriken nadirlik düzeltmesini buraya doğrudan uygulayamayız. Ancak tam olarak hangi altın kartın çekileceğini daha önce kullanılan rastgele sayılar yine etkiler.

Hangi rotayı izlediğin, kaç savaşa girdiğin, arada ek ödüller tetikleyip tetiklemediğin, ödülleri değiştiren bir kalıntı alıp almadığın…

Bütün bunlar sonunda Boss’tan sonra karşına çıkacak kartları etkileyebilir. Ödüllere ilişkin varsayımlar için bkz. [[combat]].

Dolayısıyla tahmin aracı bu cevabı öğrenmek için doğrudan “ilk sahnenin sonuna atlayıp bir göz atamaz”.

Şunu bilmesi gerekir.

> **Buraya nasıl geldin?**

### Tahminde derine indikçe asıl maliyet “geçmiş”

Bir sonucu tahmin etmenin ne kadar zor olduğunu tek başına

> oyunun başlangıcından ne kadar uzakta olduğu

belirlemez. Daha önemli olan,

> **o sonuca ulaşmak için geçmişteki durumun ne kadarını bilmemiz gerektiğidir.**

Çok geç gerçekleşen ama bağımsız bir RNG kullanan bir sonucu tahmin etmek çok kolay olabilir.

Tam tersine, daha ilk sahnede gelen bir ödül bile yol boyunca biriken duruma bağlıysa doğrudan cevap vermek çok zor olabilir.

Şimdi önce [[analysis|seed analizinde]] bildiğimiz kısımlara bakabilirsin. Tek oyunculu oyuna girdikten sonra da mevcut durumdan yola çıkıp [[path-prediction|çizdiğin rotaya]] ve seçimlerine göre bu sahnede kazanabileceklerini hesaplayabilirsin. Henüz vermediğin kararlar yine seni bekleyecek.

## Peki filtre tüm eşleşmeleri mutlaka bulur mu?

Gerçekten oynamak istediğin seed’i sana olabildiğince çabuk bulmak istiyorum. Her aramanın önce bir aralığı var. Hesabı ucuz koşullarla açıkça uymayan adayları eleyip sonra kalan seed’leri kontrol ediyoruz. Sonuçta “Doğrulandı” yazıyorsa o seed bu sorgunun son model kontrolünden geçmiştir. Bilgi kontrolü tamamlamaya yetmezse veya kontrolü kendi isteğinle atlarsan sonuç “Doğrulanmadı” olarak işaretlenir.

Gerçekten bir seçim yapman gereken bir örnek vereyim. Haritaya göre seed ararken “Kayıplı hızlı harita filtresi”ni açabilirsin. Bu seçenek haritanın oluşum aşamasındaki bir ara hâliyle ön eleme yapar. Sonunda aslında koşullarına uyacak bazı seed’leri erkenden eleme ihtimali vardır. Bu fırsatları kaçırmak istemiyorsan onu kapalı tut ve aramanın tamamlanmış haritaya göre karar vermesine izin ver. Bkz. [[map-generation|Harita oluşturma]].

Birkaç çok nadir koşulu bir araya getirdiysen ve bir aramada sonuç bulamadıysan önce ne kadar geniş bir aralığı taradığına ve hedefinin hangi varsayımlara dayandığına bak. Tüm gökyüzünde tek bir tane bile olmadığını kanıtlamak bambaşka bir iş. Bkz. [[reading-guide]] ve [[faq]].

## Neden 0.107’yi artık desteklemiyorum?

Bunun hem mühendislikle hem de seed uzayının kendisiyle ilgili nedenleri var.

Kontrol ettiğimiz 0.107.1 ve 0.108.0 sürümlerinde seed için en sonunda **32 bitlik bir kök değer** kullanılıyor.

Bunun teorik üst sınırı yalnızca

> **2³² ≈ 4,29 milyar**

0.109.0’dan itibaren normal seed’ler 64 bitlik hash kullanıyor.

Böylece

> 4,29 milyar

değerden çok daha büyük bir iç kök değer uzayına geçtik.

Sıradan bir oyun için 4,29 milyar zaten çok fazla.

Ama RT2 gibi üst üste koşullar eklediğin bir arama aracında bu uzay çok geçmeden dar gelmeye başlıyor.

Bir koşulun ortalama olarak

> on milyon farklı başlangıç noktasında yalnızca bir kez

gerçekleştiğini düşün. Üstüne başka nadir istekler eklemeye devam edersen geriye çok az fırsat kalabilir. Koşullar her zaman bağımsız değildir. Olasılıkları öylece çarpamayız. Ama en fazla yaklaşık 4,29 milyar kök değerin olduğu eski uzayda

> **bütün uzayda tek bir eşleşme bile bulunmaması**

hiç de hayal etmesi güç bir durum değil. Daha uzun bir seed metni kullanmak da bu sınırı aşmanı sağlamaz. Yeni sürümler bize keşfedecek daha çok fırsat veriyor ama onlar da her kombinasyonun bir çözümü olacağını garanti edemez.

Bir yandan da RT2’de artık bakımını yapmam gereken özellikler arasında şunlar var.

> GPU ile arama
> Daha karmaşık Neow ve kalıntı tahminleri
> Çok oyunculu oyunlar
> Haritalar
> Modlu ortamlarla uyumluluk
> Farklı mekanikleri bir araya getiren ve sayıları giderek artan koşullar

Bütün bunları 0.107’ye geri taşıyıp tam uyumlu çalıştırmak çok zor. Tek bir hash algoritması değiştirmekle bitmiyor.

Eski sürümün oyun arayüzlerini, havuzlarını, rastgele sayı kullanımını ve mekaniklerini yeniden kontrol etmek, uyarlamak ve uzun süre bakımlarını yapmak gerekiyor.

Belirgin ölçüde daha küçük ve uç koşullar üst üste geldiğinde hiç çözüm bile sunamayabilecek bir seed uzayı için bunca uyumluluk ve bakım maliyetini üstlenmenin

> **artık pek getirisi kalmadığını düşünüyorum.**

Bu yüzden RT2’de enerjimin çoğunu sonraki sürümlere ayırıyorum.

Bu, 0.107 seed’lerinin değersiz olduğu anlamına gelmiyor.

Yalnızca hedefi gitgide daha çok

> **“oyuncuların son derece uç, çok özel seed’ler bulmasına yardım etmek”**

olan bir araç için yeni sürümlerdeki daha geniş seed uzayı başlı başına çok önemli.
