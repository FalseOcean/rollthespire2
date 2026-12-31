# Rota çizerek tahmin, yol üzerindeki ödüller ve seçimler

Rota tahmini, tek oyunculu oyunundaki mevcut durumdan yola çıkar. Çizdiğin rotaya ve seçtiğin eylemlere göre bu sahnede yol boyunca neler kazanabileceğini hesaplar.

Bu özelliği istememin nedeni bir seed’i oynarken kolayca plan yapabilmekti. Ama her adımın en ince ayrıntısını girmem gerekse o sürede kendim oynayıp geri sarabilirim. Bu yüzden önce şimdiden belirlenebilen kısımlara bakabilir, karşılaştırma yapmak istediğinde sonucu etkileyecek seçimleri ekleyebilirsin.

## Tek oyunculu oyunda bir rota dene

Mevcut sahnenin haritasını açıp oyunun kendi kalemiyle bulunduğun düğümden yukarı doğru çiz. Başlangıç noktasının üzerine gelerek hediyeni seç. Bir etkinliğe denk geldiğinde seçeneğini değiştirebilirsin. Başlangıçta savaşları normal şekilde kazanacağın varsayılır. Devam etmeden önce yapman gereken bir seçim varsa alttan ilgili noktaya dönebilir, o zamana kadar hesaplanabilen kısımlara hemen bakabilirsin.

“Altın kartlar” altındaki bir kata tıklayarak oraya atla ve hangi ödül grubu olduğunu gör. Burada eşleşme olan katlar sayılır. Aynı katta birkaç kart bulunabilir. Kendi [[collections|kart grubuna]] geçerek özellikle ihtiyacın olan kartları arayabilirsin. “Karşılaştırma için kaydet”e tıkla, rotanın bir bölümünü sil ve diğer taraftan git. Karşılaştırma o anda gördüğün ödülleri ve dükkan raflarını saklar. Yolun ikinci yarısı henüz hesaplanmadıysa hemen birkaç kart eksik olduğu sonucuna varma.

## Ya Kanatlı Botlar varsa?

Önce başlangıçta Botları seç, sonra bir üst sırada normalde bağlantın olmayan bir düğüme çizgi çek. Mevcut bağlantılardan gitmek kullanım hakkı harcamaz. Başka bir kola geçerken yanda kaç hakkın kaldığına bak. Başlangıcını değiştirirsen ileride artık erişemediğin noktaların çevresinde kesik çizgili halkalar kalır. Gerçekten yola çıktıktan sonra çantandaki Botların kalan kullanım hakkı üzerinden devam edebilirsin.

## Seed arama ve analizde rota çizme

[[analysis|Seed analizinde]] sağ fare düğmesini basılı tutup bir yol çiz. Bıraktığında önizlemeye bakıp rotayı seç. Oyun içinde “Analiz planı” üzerinden aynı haritada rotanın hâlâ izleyebileceğin bölümüne bağlanabilirsin. Planı uyguladıktan sonra yolu yine kendin yürümelisin. Yoldan saparsan yolların yeniden birleştiği yerde plana dönebilirsin.

[[map-routes|Seed aramasındaki gelişmiş çizim]] bir rotanın hangi odalardan geçmesi gerektiğini belirler. Bu kontrol haritanın kendi bağlantılarını kullanır ve Kanatlı Botlar’a sahip olduğunu varsaymaz.
