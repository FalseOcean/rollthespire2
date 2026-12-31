# Geleceği nasıl tahmin edebiliyoruz?

Sahte Tüccar’dan hiçbir şey satın almadığın hâlde bir sonraki dükkanın malları neden değişebilir? Sahte Tüccar mallarını seçerken etkinliğin kendi rastgele sayı akışını, fiyatları belirlerken ise `Shops` akışını kullanır. Sen fiyatları gördüğünde sıradaki normal dükkanın kullanacağı akış çoktan ilerlemiştir.

Spire’daki pek çok rastgele işlemin başlangıç noktasını seed belirler. Bir işlemin ne sonuç vereceğini hesaplamak için hangi akıştan sayı aldığına, bu akışın ne kadar ilerlediğine ve hangi adaylar arasından seçim yaptığına bakmak gerekir. Seed ararken de seed’leri birer birer değiştirip ilgilendiğin süreci hesaplıyor ve istediğin sonucu alıp alamayacağını kontrol ediyoruz. Seed metninin nasıl bir başlangıç noktasına dönüştüğünü [[seed-history|Seed’ler, aslında ne arıyoruz?]] yazısında okuyabilirsin.

Normal bir dükkanda kart oluşturmak ve sıradan kalıntı yuvalarının nadirliğini belirlemek dükkan akışını ilerletir. Savaş ödülleri oluşturulurken ise `Rewards` kullanılır. Ödülleri gördüğün anda rastgele sayılar zaten kullanılmıştır. Ödülleri atlasan bile sonrakiler bu akışın geldiği noktadan hesaplanır.

Yeni Yaprak ile bir kart dönüştürdükten sonra Pandora’nın Kutusu’nu açarsan Kutu senin `Transformations` akışını kaldığı yerden kullanır. Şekillenen Koruluğu’nda kart dönüştürürsen etkinliğin kendi akışı kullanılır. Kutuyu iki kez aynı akış konumundan başlatabilsen bile destende kaç tane çıkarılabilir temel Saldırı ve Savunma kaldığı, Kutunun dönüştürebileceği kart sayısını belirler.

## Bir karıştırmada kaç rastgele sayı kullanılır?

Savaş Boyası gibi adayları karıştıran etkiler asıl akıştan tek bir sayı çeker. Bu sayıyla geçici bir akış başlatıp karıştırmanın tamamını ona yaptırır. Adaylara bir tane daha eklersen karıştırmanın sonucu değişebilir ama asıl akış yine tek adım ilerler. Zarlar en son lanet çektiğinde Savaş Boyası’nın kullandığı aynı kişisel akıştan sayı almaya devam eder. Lanet ararken Kapsül koşullarını nasıl dolduracağın için bkz. [[neow-bones-curse|Neow’un Zarları’ndan en son çıkan lanet]].

Daha ilerisini tahmin ederken bazı soruları cevaplamak için hangi yoldan gideceğini, kaç savaşa gireceğini ve etkinlikte ne seçeceğini de bilmek gerekir. Bu seçimlerden bir sonuç hesaplayabildiğimizde bile istediğin koşulu seed aramasında doğrudan ifade edip edemediğine bakmamız gerekiyor. Somut örnekler için bkz. [[events|Etkinlikler]] ve [[event-transform-results|Etkinliklerde kart dönüştürme]].
