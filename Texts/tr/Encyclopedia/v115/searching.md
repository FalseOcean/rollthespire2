# Aramaya başlanacak yer ve arka planda arama

## Doğal ve genişletilmiş Seed’ler

RT2 varsayılan olarak oyunun rastgele üretebildiği 12 karakterli Seed’leri arar. Basit modda hedef 30 sonuçtur ve filtre sırası otomatik belirlenir. Uzman modunda sağ üstteki arama ayarlarından sonuç sayısını ve sırayı değiştirebilirsin. Buradan “Genişletilmiş” seçeneğini seçerek 13 ve 14 karakterli Seed’leri de bulabilirsin. Oynamak için özel oyuna yapıştır.

Oyun rastgele üretim sırasında yasaklı sözcük içeren 12 karakterli Seed’leri atlar ama elle girildiğinde kabul eder. Tüm arama koşullarını aynı anda karşılama olasılığı **1 / 10B (10 milyarda 1) veya daha düşükse** RT2 bu tür eşleşmeleri de “Doğal değil · Yasaklı sözcük” etiketiyle listeler. Bunlar hedef sayıya dâhil edilmez. Örneğin tek bir Seed istediysen arama bir doğal Seed bulana kadar devam eder.

Sağ üstteki dişli simgesinden genişletilmiş aralıkta yasaklı sözcük içeren Seed’lerin gösterilmesini ayrıca açabilirsin. Basit moda döndüğünde sonraki arama doğal aralığı kullanır. Devam eden aramanın aralığı değişmez.

Bazı dönüşüm koşullarında RT2 ilk kartın zaten uyduğu oyunlardan başlayabilir. Her iki mod da bu hızlandırmayı otomatik kullanır. Bkz. [[seed-history|Seed’ler]].

## Geçmişteki koşulları yükleme

Geçmişten veya bir önayardan yüklediğin şey arama koşullarıdır. Yeni arama, şu an seçili olan ortamı ve başlangıç noktasını kullanır. Bu sefer bulmak istediğin seed sayısı ayrıca hesaplanır. Önceki sonuçları da yenileriyle birlikte görebilirsin ama eskiler bu aramanın hedefine sayılmaz. Geçmişi silmek de başlangıç noktasını sıfırlamaz.

RT2 ilk aramanın başlangıç noktasını rastgele seçer ve otomatik aramanın ilerlemesini kaydeder. Koşulları değiştirmek Seed’lerin kontrol sırasını değiştirebilir.

12 karakterli Seed’leri metin sırasına göre kontrol etmek için aramayı durdur. Sağ üstteki dişli simgesine tıkla. Arama ayarları bölümüne başlangıç Seed’ini gir ve uygula. Bu arama girdiğin metinden başlar. Sonraki aramada RT2 yöntemi yeniden otomatik seçer.

## Paneli kapattıktan sonra aramayı sürdürme

Arka planda aramayı açarsan paneli kapattığında RT2 daha az kaynak kullanarak çalışmayı sürdürür. Oyun sırasında RT2 simgesine tıklayarak sonuçları görebilir veya aramayı durdurabilirsin. Oyundan çıktığında arama durur.
