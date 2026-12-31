# Etkinliklerin sırası ve gerçekte karşılaşacağın etkinlikler

Bir seed’in her sahnedeki etkinlik sırasını tahmin etmek nispeten az hesap gerektirir ve çok yararlı bilgi verir. Ama “İlk soru işaretinde istediğim etkinlikle karşılaşır mıyım?” diye sorduğumuzda yapılacak hesaplar ve değerlendirmeler değişir. Önce soru işaretinin etkinlik odasına dönüşmesi gerekir. Oyun ayrıca o anda koşullarını karşılamadığın veya daha önce ziyaret ettiğin etkinlikleri sırada atlar. Dolayısıyla sıradaki N’inci etkinliğin N’inci soru işaretinde karşına çıkacağı söylenemez.

Rotan da bunu etkiler. Bazı rotalarda hiç soru işareti yoktur, bazılarında çok az vardır. Bir etkinliğin sırada olması, hangi yoldan gidersen git karşına çıkacağı anlamına gelmez. Önceki deneyimlerinden etkilenen etkinlikler için oraya vardığında altının, canın, desten gibi koşulların durumunu ve hangi etkinliklere daha önce girdiğini de bilmemiz gerekir. Bunların hepsini hızlı seed aramasına katmak ayrı bir hesaplama yükü getirir.

Bu yüzden belirli bir etkinliği ararken sana sıradaki yerini göstermeyi seçtim. Arama aracı mevcut ayarlarına göre aday sırasını yeniden oluşturur, ilgili başlangıçtaki etkinlik konumlarını hesaba katar ve sabit kurallar gereği uygun olmadığı bilinenleri çıkarır. Gelecekteki durumuna bağlı koşulları hâlâ sen değerlendirmelisin. Bence bu bilgiler fırsatları yakalamana yetecek kadar yol gösteriyor. Etkinlikle gerçekten karşılaşıp karşılaşmayacağını ise harita ve oyunun gidişatıyla birlikte değerlendirmelisin. Her sahnenin ayrı bir sırası vardır. Aday havuzunun sahneler arasında paylaşılması aynı sırayı da paylaştıkları anlamına gelmez.

## Önce soru işaretlerinin oda türünü filtrele

Bazen belirli bir etkinliği garantiye alman gerekmez. Yalnızca ilk birkaç soru işaretinin savaşa veya sandığa dönüşmemesini istersin. Bunun için etkinlik sayfasında **ilk sahnenin ilk 1, 2 veya 3 soru işaretinin hepsinin etkinlik odası olmasını** isteyebilirsin.

Hesap, soru işaretlerine giriş sırasına göre yapılır. Bitişik dükkanların oda türlerine getirdiği kısıtlamalar göz ardı edilir. {{relic:JUZU_BRACELET}} yalnızca başlangıçta aldığını açıkça belirtirsen sende kabul edilir. Çok oyunculu oyunda herhangi bir oyuncunun aldığını açıkça belirtmesi yeterli. Yol boyunca kalıntıyı edinme veya kaybetme olasılıkları hesaplanmaz.

Sahne değiştiğinde oda türlerinin olasılıkları baştan başlar ama soru işaretlerinin kullandığı rastgele sayı akışı önceki sahnede kaldığı yerden devam eder. İkinci ve üçüncü sahnede hangi odaların çıkacağı daha önce kaç soru işaretinden geçtiğine de bağlı. Bu nedenle bu arama koşulunu yalnızca ilk sahne için ekledim. Bir seed bulduktan sonra [[map|haritada]] önceki sahnelerin rotalarını seçip sonrasına bakabilirsin.

Bu koşul “Soru işareti önce hangi tür odaya dönüşecek?” sorusunu cevaplar. Haritada yeterince soru işareti olup olmadığını ve istediğin etkinlikle karşılaşıp karşılaşamayacağını anlamak için rotaya ve etkinliğin uygunluk koşullarına da bakmak gerekir.

Etkinlik filtreleri için bkz. [[events|Etkinlikler]], seed bilgilerinde haritayı kullanmak için bkz. [[map|Harita]].
