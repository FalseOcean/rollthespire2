# Keluarga, cara mengelompokkan perhitungan yang berkaitan

Tujuan jangka panjang saya adalah agar setiap kebutuhan pencarian benih yang bisa diutarakan pemain pada akhirnya punya cara penyelesaian yang efisien, benar, dan mudah dipakai. Untuk itu, saya berusaha merumuskan kebutuhan tersebut menjadi syarat yang jelas lalu menerjemahkannya menjadi perhitungan penyaringan yang bisa dijalankan dengan cepat. Ini perlu upaya jangka panjang untuk mengikuti mekanisme permainan dan kebutuhan pemain, terus merawat, melengkapi, dan mengoptimalkan program. Keluarga adalah salah satu cara kami menata perhitungan itu agar selangkah demi selangkah makin dekat dengan tujuan tadi.

## Satu benih, banyak pertanyaan berbeda

Kamu mungkin ingin mendapat pusaka tertentu di awal, melihat kartu tertentu di beberapa pertarungan pertama, memperoleh hasil yang diinginkan dari suatu Event, ditambah peta yang cocok dengan gaya bermainmu. Semua itu bersama-sama menjadi satu permintaan pencarian benih.

Dari benih, penyaring merekonstruksi proses acak yang diperlukan untuk menjawab pertanyaan tadi. Ada hasil yang hanya perlu satu undian, ada yang perlu membuat hadiah beberapa kali berturut-turut, ada yang perlu mengocok dan menelusuri kandidat. Untuk peta, rute juga perlu dibuat dan ditata. Cara menghitung dan biayanya berbeda-beda.

Beberapa pekerjaan berkaitan erat. Asumsinya bisa disiapkan bersama, posisi angka acaknya bisa diteruskan, dan satu perhitungan bisa menilai beberapa sasaran sekaligus. Saya mengelompokkan pengamatan dan perhitungan yang berkaitan ini dalam satu keluarga agar bisa ditangani bersama.

Pembagian keluarga memperhitungkan asumsi bersama, pemakaian angka acak, biaya komputasi, dan arti sebenarnya dalam permainan. Karena itu, bagian antarmuka tak harus berpasangan satu lawan satu dengan keluarga. Misalnya, tawaran Neow, isi kapsul, dan jumlah hasil transformasi lintas sumber bisa ditangani keluarga berbeda. Sebaliknya, pemeriksaan pusaka Toko dan kantong pusaka lain bisa digabung dalam keluarga pusaka.

## Memberi fokus yang jelas untuk optimasi

Keluarga juga memberi cara sederhana dan jelas untuk menata optimasi. Kita bisa menganalisis pekerjaan yang perlu dilakukan dalam satu keluarga, lalu menata dan menerapkan perbaikan di dalamnya.

Asumsi mana yang bisa disiapkan lebih awal? Perhitungan acak mana yang bisa dikurangi pengulangannya? Kandidat mana yang bisa disisihkan lebih cepat? Bagaimana sebaiknya CPU atau GPU menjalankan bagian pekerjaan yang sama? Semua pertanyaan ini kini punya fokus yang konkret.

Dengan begitu, lebih mudah melihat perhitungan apa yang berhasil dihemat satu keluarga dan seberapa besar percepatannya. Berbagai kombinasi filter yang memakai bagian perhitungan yang sama juga bisa memanfaatkan perbaikan itu. Bila sebuah keluarga jadi lebih hemat, kelebihan barunya bisa tercermin dalam urutan pelaksanaan dan dimanfaatkan pencarian selanjutnya.

Optimasi jangka panjang pun bisa terus dilakukan pada satuan kerja yang jelas ini. Serumit apa pun syaratnya, kita bisa kembali dulu ke keluarga terkait untuk menganalisis apa yang sebenarnya diperlukan dan bagian mana yang masih layak diperbaiki.

## Bagikan syarat yang sudah diketahui sejak awal, hitung tiap benih semandiri mungkin

Hasil antarkeluarga tentu bisa berkaitan. Mendapat Pilar Mantra di awal mengubah hadiah pertarungan berikutnya. Pusaka di dalam kapsul juga bisa memengaruhi perhitungan selanjutnya.

Jika pemain sudah jelas meminta benar-benar memperoleh Pilar Mantra sejak awal, asumsi itu diketahui sebelum pencarian dimulai. Keluarga hadiah pertarungan bisa langsung menyiapkan perhitungan dengan asumsi Pilar Mantra dimiliki. Keluarga Neow bertugas memeriksa apakah benih ini benar-benar memenuhi syarat awal tadi. Masing-masing tetap harus memajukan alur angka acak sesuai pemakaian yang semestinya.

Jadi saat menyiapkan masukan, kita bisa mempertimbangkan seluruh permintaan sambil menjaga agar perhitungan tiap benih semandiri mungkin. Berdasarkan benih yang sama dan asumsi yang sudah disiapkan, setiap keluarga memulihkan keadaan yang dibutuhkannya sendiri. Antarkeluarga biasa, yang terutama diteruskan adalah identitas benih yang tersisa.

Ini juga memberi keluwesan dalam urutan pelaksanaan. Perhitungan hadiah pertarungan sudah tahu syarat “wajib mendapat Pilar Mantra”, jadi tak perlu selalu menunggu keluarga Neow selesai menghitung tiap benih hanya untuk mendapat informasi ini. Pada akhirnya, seluruh permintaan tetap harus dipenuhi oleh benih yang sama dan satu rangkaian pilihan yang selaras.

## Seberapa jauh isi kapsul perlu dihitung?

Mungkin kamu hanya meminta kapsul di awal tanpa menentukan sama sekali pusaka di dalamnya. Jika ingin melanjutkan dengan menyaring hadiah pertarungan, kita perlu melihat apa yang benar-benar diberikan kapsul pada benih ini. Dalam pencarian pemain tunggal, meski Pilar Mantra tak tertulis dalam syarat, jika benar-benar diperoleh, jumlah kelompok hadiah tetap berubah. Fakta perolehan mana yang perlu diteruskan bergantung pada apa yang ditanyakan syarat selanjutnya. Lihat [[combat-rarity-relics|kartu Langka dan pusaka yang memengaruhi hadiah]].

Ini juga alasan keluarga kadang mengulang rangkaian tindakan sebelumnya. Satu pengambilan yang jelas bisa menghubungkan beberapa bagian perhitungan. Kadang kita cukup tahu berapa langkah alur acak sudah maju. Kadang seluruh kelompok pilihan perlu dibuat untuk mengetahui hasil mana yang dipakai berikutnya. Syarat yang sudah kamu nyatakan dengan jelas bisa langsung dipakai untuk menyiapkan perhitungan ini.

## Memilih pemeriksaan pertama berdasarkan biaya dan kemampuan menyisihkan kandidat

Dengan keluarga-keluarga ini, satu benih bisa disaring bertahap. Kandidat yang sudah pasti gagal keluar sedini mungkin. Keluarga berikutnya hanya memproses sisanya.

Namun, penyaring yang sangat kuat belum tentu layak didahulukan. Misalkan A memerlukan 1 satuan komputasi per benih dan menyisihkan sembilan dari sepuluh kandidat. B memerlukan 10 satuan dan menyisihkan sembilan puluh sembilan dari seratus. Dalam contoh sederhana saat keduanya independen dan biaya per pemeriksaan relatif tetap, lebih hemat memakai A yang murah untuk menyisihkan sebagian besar kandidat dulu, lalu memakai B untuk sedikit sisanya.

Hubungan ini bisa ditulis sebagai berikut.

```text
c = biaya komputasi untuk memproses satu masukan pada satu tahap
s = proporsi yang tersisa
1-s = proporsi yang disisihkan

Biaya per kandidat yang disisihkan = c / (1-s)
```

Makin kecil nilainya, makin sedikit perkiraan komputasi untuk menyisihkan satu kandidat dan makin layak pemeriksaan itu didahulukan. Planner bisa memakai informasi ini untuk menyusun urutan langkah demi langkah, sementara penanganan syarat rumit dan optimasi perhitungan tertentu lebih banyak dilakukan dalam keluarga.

Pelaksanaan sebenarnya juga perlu memperhitungkan syarat yang sudah lolos, perbedaan antara masukan lengkap dan kandidat yang tinggal tersebar, serta batas implementasi gabungan yang ada. Model sederhana ini membantu memilih urutan yang masuk akal dan memadai, tanpa menjamin urutan paling optimal untuk semua syarat yang saling berkaitan dan semua perangkat.

## Perkiraan dan verifikasi untuk membantu pencarian sebenarnya

Tujuan utama penaksiran biaya keluarga adalah membantu pencarian dengan menempatkan perhitungan yang hemat pada urutan yang wajar dan memungkinkan optimasi baru segera dimanfaatkan. Perkiraan kasar yang beralasan boleh dipakai. Ketiadaan taksiran biaya saja tak selayaknya menghalangi pencarian yang sebenarnya bisa berjalan.

Peluang terpenuhinya syarat, proporsi kandidat yang lolos dari suatu keluarga, dan ETA punya kegunaan masing-masing. Kelangkaan permintaan lengkap bisa berbeda dengan kemampuan satu keluarga menyisihkan kandidat sejak awal. Perkiraan waktu tunggu perlu memperhitungkan rencana pelaksanaan yang sudah dipilih. ETA masih bisa disempurnakan, tetapi fungsi utamanya sebagai acuan. Demi sedikit tambahan presisi, tak seharusnya setiap kombinasi syarat dan pengaturan wajib ditaksir biayanya dulu.

Benih yang lolos penyaringan cepat keluarga masih harus dinilai berdasarkan seluruh permintaan dan asumsi yang dinyatakan. Hanya hasil yang bisa dipastikan memenuhi syarat yang ditandai terkonfirmasi. Kandidat yang belum terkonfirmasi mempertahankan statusnya. Jika kamu sengaja mengaktifkan [[map-generation|filter cepat peta yang bisa melewatkan hasil]], beberapa benih mungkin terlewat di tengah proses. Benih yang tersisa tetap diperiksa dengan peta lengkap seperti biasa.

Keluarga memberi satuan yang bisa terus dikembangkan untuk perhitungan dan optimasi, sekaligus membantu menjelaskan pertimbangan di balik pilihan tadi. Seiring bertambahnya mekanisme permainan dan kebutuhan pemain, saya akan terus melengkapi dan memperbaiki tiap bagian ini agar makin banyak kebutuhan bisa diwujudkan menjadi syarat penyaringan yang benar-benar enak dipakai.
