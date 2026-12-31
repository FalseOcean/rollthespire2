# Darv’ın sahnelere dağıtılması ve kalıntı seçenekleri

Modsuz 0.115.0’da ortak havuzdaki tek Kadim Darv’dır. İkinci veya üçüncü sahnede çıkabilir. **Bir sahneye atanması yalnızca o sahnenin aday havuzuna girdiği anlamına gelir. Onunla karşılaşacağın garanti değildir.** Aşağıdaki olasılıklar tüm kilitleri açık modsuz oyuna dayanır. Bkz. [[default-environment]].

## Atamadan sonra bir de Kadim seçilir

Dünya oluşturulurken ikinci ve üçüncü sahne sırayla işlenir. Önce Darv’ın ikinci sahneye atanıp atanmayacağına karar verilir. Atanmazsa bu kez üçüncü sahneye atanıp atanmayacağı belirlenir. Bir sahneye atandığında ortak havuzdan çıkarılır ve sonraki sahneye giremez.

| Sonuç | Atanma olasılığı | Sonunda karşılaşma olasılığı |
| --- | --- | --- |
| İkinci sahne | 1/2 | Yaklaşık 1/8 |
| Üçüncü sahne | 1/4 | Yaklaşık 1/16 |
| İki sahneye de atanmadı | 1/4 | — |

Örneğin ikinci sahneye atanırsa Darv, Orobas, Pael ve Tezcatara ile birlikte dört adaydan biri olur. Ardından sahnede gerçekten çıkacak Kadim seçilir.

## İki sahnenin kalıntı havuzları

Her iki sahnede de şu yedi temel aday bulunur.

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

Bir oyun değiştiricisi oyuncunun destesini boşaltıyorsa {{relic:PANDORAS_BOX}} kullanılamaz.

İkinci sahnede bunlara {{relic:ECTOPLASM}}, {{relic:SOZU}}, {{relic:PHILOSOPHERS_STONE}} ve {{relic:VELVET_CHOKER}} eklenir. Genellikle **11 normal aday** vardır. Üçüncü sahnede {{relic:ECTOPLASM}} ve {{relic:SOZU}} artık yoktur. {{relic:PHILOSOPHERS_STONE}} ile {{relic:VELVET_CHOKER}} kalır ve genellikle **9 aday** bulunur.

## Karıştırma ve {{relic:DUSTY_TOME}} dalı

Oyun önce her aday grubundan bir kalıntı seçer, ardından seçilen kalıntıları karıştırır. Modsuz oyunda her grupta yalnızca bir kalıntı olsa bile rastgele seçim işlemi yapılır ve Darv’ın kendi etkinlik akışı ilerler. Tahmin sırasında bu çağrıları atlayamayız.

Ardından eşit olasılıklı iki sonuçtan biri gerçekleşir. Ya **ilk üç kalıntı tutulur** ya da **ilk ikisi tutulup üçüncü yuvaya {{relic:DUSTY_TOME}} eklenir**. {{relic:DUSTY_TOME}} normal karıştırmaya katılmaz. Doğrudan **1/2** olasılıkla çıkar. Belirli iki normal kalıntıyla birlikte sunulabilir. Yanına üçüncü bir normal kalıntı daha eklenemez.

Uygun normal aday sayısı n ise belirli bir kalıntının çıkma olasılığı iki dalın ortalaması olan **(3/n + 2/n) ÷ 2 = 5/(2n)** değeridir. Bu yüzden varsayılan olarak ikinci sahnede yaklaşık **%22,7**, üçüncü sahnede yaklaşık **%27,8** olur. {{relic:PANDORAS_BOX}} gibi adaylar çıkarılırsa yeniden hesaplamak gerekir.

## RT2 ne kadarını kontrol edebiliyor?

RT2’de Darv’ın sahnesini, belli bir kalıntıyı sunmasını veya birkaç kalıntıyı aynı anda sunmasını şart koşabilirsin. {{relic:DUSTY_TOME}} seçenekler arasına girdiğinde içeriği de mevcut oyuncunun Rewards RNG akışı ve uygun Kadim kartları havuzuna göre hazırlanır. **Sunulmasını filtrelediğinde içindeki kartlar ayrıca filtrelenmez.** Rastgeleliğin genel ilkeleri için bkz. [[why-predictable]], kimlik, uygunluk ve seçenekler arasındaki fark için bkz. [[ancient]].

{{relic:ASTROLABE}} veya {{relic:PANDORAS_BOX}} seçtikten sonra dönüştürme sonuçlarını da belirtebilirsin. Hedeflerin, kart sayısının ve önceki dönüştürmelerin sonuç üzerindeki etkileri için bkz. [[transform|Dönüştürme kombinasyonları]].
