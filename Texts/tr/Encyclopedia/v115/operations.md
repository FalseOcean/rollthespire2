# Eylem tahmini

Başta oyun içi tahmin yapmayı planlamamıştım. Sonra kendim oynarken merak ettiğim şeyler gitgide çoğaldı. Seed aramayı, analizi ve oyun içindeki eylemleri de tek bir modda bir araya getirmek istiyordum. Ben de oturup kendi tahmin aracımı yaptım.

Ben Tam modu açıyorum. Adil modu tasarlarken Random Foreseer’dan esinlendim. Kapsamı olabildiğince oyunu kaydedip yeniden yükleyerek tekrar deneyebileceğin eylemlerle sınırlı tutmaya çalıştım.

Tek oyunculu ve çok oyunculu oyunlar için ayrı ayarlar var. Güncellemeden önceki ayarların tek oyunculu oyun için korunur. Çok oyunculu oyunda varsayılan olarak kapalıdır.

- **Kapalı** eylem sonuçlarının önizlemesini gizler.
- **Adil** yalnızca oyunu yeniden yükledikten sonra aynı odada tekrar deneyebileceğin eylemleri gösterir. Çok oyunculu oyunda kurucunun kaydı yükleyip takımın tekrar deneyebileceği eylemler esas alınır. Örneğin bir sandıkta aynı ödülü isteyenler aynı oyları vererek tekrar deneyebilir. Sonraki oda ve savaş sonunda iksir düşüp düşmeyeceği gibi tahminler gizlenir.
- **Tam** desteklenen önizlemeleri gösterir. Random Foreseer ile birlikte kullanıldığında yinelenen tahminleri otomatik gizlerken diğer modda hangi seçeneklerin açık olduğuna da bakılır.

## Hangi eylemlerin sonuçlarını görebilirim?

Eylem tahmini o anki oyun durumunu okur. Art arda birkaç eylem yaptığında önceki seçimin bir sonrakinin başlangıç noktasını çoktan değiştirmiştir. Yeni duruma göre tekrar bakmalısın. Kesinleşen kısımlar hemen gösterilebilir. Sonraki etkiler ise modelin bunları hesaplayabilmesine bağlıdır.

Seçim yaparken işine yarayacak, sonucu nispeten istikrarlı konulara öncelik veriyorum. Kolayca değişen ve kararını pek nadir etkileyecek bir sonuç içinse tahmin yapmaya bu kadar emek vermeye değer mi diye düşünüyorum. Ayrıca bkz. [[top-bar|Üst çubuk tahmini]] ve [[mods|Modlar]].
