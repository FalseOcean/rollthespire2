# Sık sorulan sorular ve beklenmedik sonuçları inceleme

## Aynı seed neden farklı sonuçlar veriyor?

Önce oyun sürümünü, karakteri ve kilidi açık içerikleri karşılaştır. Çok oyunculu oyunda oyuncu sırasına da bak. Oyuna girdikten sonra hangi rastgele sayı akışının ne kadar ilerlediğini, aday havuzunda neler kaldığını ve sonucu etkileyen hangi seçimleri yaptığını incele. Bkz. [[why-predictable|Tahminin temelleri]].

## Doğrulanmış bir sonucu nereye kadar tekrarlayabilirim?

“Doğrulandı” ifadesi bu sorgudaki koşullar için geçerlidir. Örneğin Zarları ve belirli kartları aradıysan bu koşulların aynı başlangıçta karşılanması için sonuçta yazan alma sırasına ve kart seçimlerine uyman gerekir. Son kontrolü atladığında veya model karara varamadığında aday “Doğrulanmadı” durumunda kalır. Favorilere eklediğinde de bu durum kaydedilir. Bkz. [[default-environment|Varsayılan ortam]].

## Aradığım etkinliği bulduğum hâlde soru işaretinde neden karşıma çıkmadı?

Etkinlik sırası bilinen koşullar uygulandıktan sonra adayların dizilişini gösterir. Bir soru işaretine girdiğinde önce oda türü belirlenir. Etkinlik çıkarsa hangi adayların o an uygun olduğuna ve hangileriyle daha önce karşılaştığına da bakılır. Bkz. [[event-appearance|Etkinliklerle karşılaşma]].

## Savaş ödüllerinde “art arda” denince ara vermeden mi savaşmam gerekiyor?

Önemli olan ödül akışı ve ödül kurallarının kaldığı yerden devam edip edemediğidir. İki savaş arasında yalnızca bir dinlenme yerinde dinlendiysen hesap devam edebilir. Arada bir etkinlikte kart seçebileceğin bir ödül grubu oluşturulduysa sonraki savaşın akışı kullanacağı nokta değişebilir. Bkz. [[combat|Savaş ödülleri]] ve [[combat-neow|Ödül akışının başlangıcı]].

## Dükkandaki renksiz kartlarla dükkana özel kalıntılar birlikte mi değişir?

İkisi farklı ilerler. Renksiz kartlar dükkanın rastgele sayı akışını kullanır, dükkana özel kalıntılar ilgili kalıntı torbasından çekilir. Sahte Tüccar’ın ürünlerine fiyat biçmesi dükkan akışını ilerletir. O dükkana ait özel kalıntı sırası ise ancak normal dükkanın stoku oluşturulurken kullanılır. Bkz. [[shop-stability|Dükkanın durumu]] ve [[relic-shop-consumption|Dükkanın kalıntı torbası]].

## Bir etkinlikte başka bir kartı dönüştürebilir miyim?

Aramada bulduğun kartı elde etmek istiyorsan varsayımdaki başlangıç kartını sakla ve etkinlikte ilgili seçeneği ve o kartı seç. Yeni aldığın bir kartı kullanırsan bazen aday havuzu bile değişir. Bkz. [[event-transform-results|Etkinliklerde kart dönüştürme]] ve [[transform|Dönüştürme kombinasyonları]].

## Çok oyunculu oyunda oyuncu sırası veya alma sırası değişirse sonuç etkilenir mi?

Oyuncu sırasını değiştirmek kişisel rastgele sayı akışının başlangıcını değiştirir. İki kişi de Zarları seçtiyse birbirlerini beklemeden ödüllerini alabilirler. Kendi iki kalıntından hangisini önce aldığın, diğerinin sana vereceği sonucu değiştirebilir. Ortak sandık torbası gibi tüm masanın paylaştığı durumlar için herkesin daha önce gerçekte neler aldığına da bakmak gerekir. Bkz. [[multiplayer|Çok oyunculu başlangıç]] ve [[multiplayer-shared|Ortak koşullar]].

## Açtığım kilitler, sürümüm veya modlarım farklıysa yine de kullanabilir miyim?

Sorguyu gerçekten kilidini açtığın ve keşfettiğin içeriklere göre ayarla. Sürümün ve modların hangi sonuçları değiştireceği, bu sorguda kullanılan mekaniğin hangi bölümünü değiştirdiklerine bağlı. Bkz. [[default-environment|Varsayılan ortam]] ve [[mods|Modlar]].

## Kristal Küre’de hedef görünmüyorsa onu alamayacağım anlamına mı gelir?

Önce hesabın bitip bitmediğine bak. Duraklatılmışsa aramayı sürdürebilirsin. Başka bir hedef seçtiğinde de yeniden kontrol yapılır. Bkz. [[crystal-assistant|Kristal Küre yardımcısı]].

## Programdaki bir sorunu ne zaman bildirebilirim?

Çökmeleri, arayüz sorunlarını, aramayla oyunda aldığın sonuçların uyuşmadığı durumları bildirebilirsin. “Sorun bildir” ile günlük paketini dışa aktar. Elinde varsa seed’i, ayarlarını ve oyunda ne yaptığını da eklemen hangi adımda sorun çıktığını bulmayı kolaylaştırır.

## Geliştirici notları nedir?

Geliştirici notları modun mevcut sürümüyle birlikte yayımlanır. Tüm geçmiş için Steam sürüm notlarına ve projenin CHANGELOG dosyasına bakabilirsin. Oyun mekaniklerine ilişkin yazıları [[reading-guide|Okuma rehberinden]] bulabilirsin.
