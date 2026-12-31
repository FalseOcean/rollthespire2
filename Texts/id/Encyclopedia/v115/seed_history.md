# Benih, apa sebenarnya yang kita cari?

Saat bicara tentang “satu benih”, biasanya yang kita lihat adalah rangkaian seperti

> [[seed:001W48N6QUWB]]

yang terdiri dari sejumlah karakter.

Mudah sekali kita mendapat kesan seperti ini.

> Rangkaian berbeda berarti permainan berbeda.
> Teruslah mencoba rangkaian lain, pasti akan ada lebih banyak hasil.

Namun, begitu benar-benar mulai membuat penyaring benih, ternyata kenyataannya sedikit lebih aneh.

## Seberapa besar sebenarnya sebuah benih?

Secara bawaan, STS2 membuat benih sepanjang **12 karakter**. Benih alami RT2 mengikuti aturan yang sama.

Untuk tiap posisi ada **34 karakter baku** yang bisa dipilih. Agar pemain tak salah membaca karakter seperti

> `O` dan `0`, atau `I` dan `1`

saat menyalin benih, permainan mengubah masukan menjadi huruf besar, mengganti `O` dengan `0` dan `I` dengan `1`, serta membuang spasi di kedua ujung.

Namun, **format pembuatan bawaan hanya sebagian dari format masukan yang diterima**. Kolom benih kustom di permainan juga menerima teks dengan panjang berbeda. Kamu tak harus memasukkan tepat 12 karakter ini.

Untuk 12 karakter itu saja, jumlah kemungkinan teksnya adalah

> **34¹² ≈ 2.386 × 10¹⁸**

atau sekitar

> **2,38 kuintiliun rangkaian karakter.**

Sudah sangat besar. Ini jumlah kombinasi formatnya. Saat membuat benih otomatis, permainan juga menyaring kata-kata yang tidak pantas.

Namun, permainan tak langsung memakai 12 karakter ini untuk menghasilkan setiap hasil acak.

Masih ada satu langkah lagi.

## Di balik benih ada hash

Permainan mengubah teks benih yang sudah dinormalisasi menjadi angka internal melalui fungsi hash.

Untuk benih biasa, xxHash64 menghasilkan nilai akar internal **64 bit**.

Artinya, ruang angka nilai akar internal memiliki

> **2⁶⁴ ≈ 1.845 × 10¹⁹**

kemungkinan nilai.

Ada hubungan yang sangat menarik di sini.

> **Ruang nilai akar 64 bit ternyata lebih besar daripada ruang teks benih standar 12 karakter.**

`34¹²` hanya sekitar **12.94%** dari `2⁶⁴`. Bahkan jika tiap rangkaian standar mengarah ke nilai akar berbeda, paling banyak sebesar itulah cakupannya. Jika ada benturan hash, cakupan sebenarnya lebih kecil lagi.

Jadi, tak setiap nilai akar 64 bit yang mungkin punya padanan benih standar 12 karakter.

Dengan kata lain,

> **di dalam permainan ada “semesta titik awal pengacakan” yang lebih besar daripada ruang teks benih standar. Format standar ini hanya bisa menjangkau sebagian darinya.**

Ini tak berarti semua bentuk teks yang diterima kolom benih kustom juga hanya bisa menjangkau 12.94% tadi. Namun, dari ukuran kedua ruang saja sudah bisa dipastikan bahwa banyak nilai akar tak punya padanan benih standar 12 karakter.

RT2 bisa menghitung nilai akar dari teks benih, atau mencari nilai akar yang cocok dahulu lalu mencari teks yang bisa dimasukkan ke gim.

Misalnya, aku ingin Lembaran Baru dari Neow menghasilkan Kobarkan. Aku bisa mencoba setiap benih atau mulai dari permainan yang transformasi pertamanya menghasilkan Kobarkan, lalu memeriksa apakah Neow menawarkan Lembaran Baru dan syarat lain terpenuhi.

Untuk benih alami, tetap harus ada teks 12 karakter yang bisa dihasilkan gim secara acak. Di mode Pro, [[searching|rentang yang diperluas]] memungkinkan teks yang lebih panjang sehingga permainan yang sebelumnya tak terjangkau kini bisa dimainkan.

Rangkaian berbeda masih mungkin menghasilkan hash yang sama. Dengan versi, konfigurasi, dan tindakan terkait yang sama, keduanya bisa berangkat dari titik awal pengacakan yang sama dan memperoleh hasil terkait yang sama pula. Untuk hubungan keadaan acak dan tindakan, lanjutkan ke [[why-predictable]].

## Apa sebenarnya yang dilakukan penyaring?

Saya suka membayangkan seluruh ruang teks benih sebagai langit penuh bintang.

Setiap benih yang bisa kamu masukkan adalah sebuah bintang. Ada bintang-bintang yang namanya berbeda tetapi mungkin membawa kita ke titik awal yang sama.

Sering kali, yang ingin kita ketahui bukanlah

> “Apa saja seluruh isi planet ini?”

Kita hanya punya satu permintaan.

> “Tolong carikan saya bintang-bintang di langit ini yang punya ciri tertentu.”

Itulah tugas **penyaring**.

Contohnya,

> Di awal harus mendapat pusaka Neow tertentu.
> {{relic:NEOWS_BONES}} harus memuat dua pusaka tertentu.
> {{relic:LEAFY_POULTICE}} harus menghasilkan kartu tertentu lewat transformasi.
> Bos Babak pertama harus Bos tertentu.

Penyaring terus mengambil benih, memulihkan bagian keadaan acak yang benar-benar diperlukan syarat ini, lalu bertanya,

> **Cocok?**

Kalau sudah pasti tak cocok, langsung beralih ke benih berikutnya. Kalau belum bisa dipastikan, simpan untuk verifikasi selanjutnya.

Itu sebabnya beberapa syarat yang tampak sangat rumit sebenarnya bisa disaring dengan sangat cepat.

Misalnya,

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → hasil transformasi tertentu

Bagi pemain, ini sudah merupakan rangkaian syarat yang panjang.

Namun, semuanya terjadi sangat awal dan riwayat pengacakan yang perlu dipulihkan sangat pendek. Lihat [[neow-offer]] dan [[neow-transform]] untuk pilihan dan asumsi transformasi yang spesifik.

Dari sudut pandang komputer, bahkan sebelum sempat benar-benar “mendarat” di bintang ini, ia sudah tahu apakah ini bintang yang kita cari.

## Alat prediksi melakukan pekerjaan lain

Yang dihadapi alat prediksi adalah

> **satu benih yang sudah ditentukan.**

Kini kita tak lagi bertanya,

> “Apakah benih ini memenuhi syarat?”

Kita mulai bertanya,

> “Sebenarnya apa saja isi benih ini?”

Jika menyaring berarti mencari bintang di langit, memprediksi lebih mirip

> **benar-benar mendarat di salah satu bintang lalu menjelajahinya.**

Saat baru mendarat, banyak hal mudah dilihat.

Misalnya,

> Apa yang ditawarkan Neow?
> Siapa Bosnya?
> Bagaimana urutan awal kantong pusakanya?
> Seperti apa petanya?

Sebagian besar informasi ini sudah ditentukan sejak awal permainan. Prediksinya tak perlu jauh menelusuri proses.

Namun, kalau kamu lanjut bertanya,

> **Apa hadiah kartu Langka setelah mengalahkan Bos Babak pertama?**

situasinya sangat berbeda.

Sebab, untuk mengetahui hadiah ini, melihat

> Benih + Bos

saja belum cukup.

Sebelum mencapai Bos, pemain mungkin sudah menemui banyak hadiah pertarungan yang terus memajukan keadaan acak Rewards terkait. Hadiah kartu Langka reguler dari Bos memakai peluang kartu Langka yang tetap. Penyesuaian kelangkaan yang terkumpul dari hadiah biasa tak bisa langsung diterapkan di sini. Namun, kartu Langka mana yang terundi tetap dipengaruhi pemakaian angka acak sebelumnya.

Rute mana yang kamu tempuh, berapa pertarungan yang kamu jalani, adakah hadiah tambahan yang terpicu di tengah jalan, adakah pusaka yang kamu dapat yang mengubah hadiah…

Semuanya bisa memengaruhi kartu yang muncul setelah Bos. Lihat [[combat]] untuk asumsi hadiah terkait.

Jadi untuk mengetahui jawabannya, alat prediksi tak bisa langsung “lompat ke akhir Babak pertama dan mengintip sebentar”.

Ia perlu tahu

> **bagaimana kamu bisa sampai ke sini.**

### Makin jauh prediksi, yang benar-benar mahal adalah “riwayat”

Jadi, sulit tidaknya memprediksi suatu hasil tak sepenuhnya bergantung pada

> seberapa jauh hasil itu dari awal permainan.

Yang lebih penting adalah

> **berapa banyak keadaan sebelumnya yang perlu dipastikan untuk mendapat hasil itu.**

Hasil yang baru muncul sangat belakangan tetapi memakai RNG mandiri bisa sangat mudah diprediksi.

Sebaliknya, hadiah yang sudah muncul di Babak pertama pun bisa sulit dijawab langsung jika bergantung pada keadaan yang terkumpul sepanjang jalan.

Sekarang kamu bisa melihat dulu bagian yang sudah diketahui di [[analysis|analisis benih]]. Setelah masuk permainan tunggal, kamu bisa memperkirakan perolehan Babak ini dari keadaan saat ini menurut [[path-prediction|rute yang kamu gambar]] dan pilihanmu. Keputusan yang belum kamu ambil tetap menunggu kamu sendiri yang menentukannya.

## Apakah penyaring selalu bisa menemukan semuanya?

Saya ingin membantumu secepat mungkin menemukan benih yang benar-benar ingin kamu mainkan. Setiap pencarian dimulai dengan suatu rentang. Syarat yang murah dihitung dipakai untuk menyisihkan kandidat yang jelas tak cocok, lalu benih yang tersisa diperiksa. Tanda “Terkonfirmasi” berarti hasil lolos pemeriksaan model terakhir untuk kueri kali ini. Jika informasi tak cukup untuk menyelesaikan pemeriksaan atau kamu sengaja melewatinya, hasil ditandai “Belum terkonfirmasi”.

Berikut satu contoh pilihan yang perlu dipertimbangkan. Saat mencari benih berdasarkan peta, kamu bisa mengaktifkan “Filter cepat peta yang bisa melewatkan hasil”. Filter ini lebih dulu menyaring berdasarkan peta yang baru separuh dibuat, sehingga benih yang peta akhirnya sebenarnya cocok bisa tersisih lebih awal. Untuk mempertahankan peluang itu, biarkan filter nonaktif agar penyaringan memakai peta lengkap. Lihat [[map-generation|pembuatan peta]].

Kalau beberapa syarat sangat langka digabungkan dan satu pencarian belum memberi hasil, lihat dulu seberapa luas rentang yang sudah diperiksa dan asumsi apa yang diperlukan sasaran. Membuktikan bahwa tak ada satu pun yang cocok di seluruh langit adalah pekerjaan lain. Lihat [[reading-guide]] dan [[faq]].

## Mengapa saya tak lagi menyesuaikan RT2 untuk 0.107?

Alasannya menyangkut rekayasa perangkat lunak sekaligus ruang benih itu sendiri.

Pada 0.107.1 dan 0.108.0 yang sudah diperiksa, benih akhirnya memakai **nilai akar 32 bit**.

Batas teoretisnya hanya

> **2³² ≈ 4,29 miliar**

Sejak 0.109.0, benih biasa memakai hash 64 bit.

Dari

> 4,29 miliar

ruang nilai akar internal berkembang menjadi jauh lebih besar.

Untuk bermain biasa, 4,29 miliar sudah banyak sekali.

Namun, untuk penyaring benih seperti RT2 yang syaratnya terus ditumpuk, ruang itu akan segera terasa sempit.

Misalkan suatu syarat rata-rata muncul

> sekali dalam sepuluh juta titik awal yang berbeda.

Tambahkan lagi syarat langka lainnya, mungkin hanya sedikit peluang tersisa. Syarat-syarat itu belum tentu independen sehingga peluangnya tak bisa begitu saja dikalikan. Namun, di ruang lama dengan paling banyak sekitar 4,29 miliar nilai akar, kemungkinan bahwa

> **tak ada satu pun hasil yang cocok di seluruh ruang**

sama sekali tak sulit dibayangkan. Teks benih yang lebih panjang pun tak bisa melampaui batas ini. Versi baru memberi lebih banyak kesempatan untuk menjelajah, tetapi tetap tak menjamin setiap kombinasi punya solusi.

Sementara itu, fitur yang kini harus dirawat RT2 sudah mencakup

> Pencarian GPU.
> Prediksi Neow dan pusaka yang lebih rumit.
> Permainan multipemain.
> Peta.
> Penanganan kompatibilitas lingkungan bermod.
> Makin banyak syarat gabungan lintas mekanisme.

Membawa semua ini kembali ke 0.107 dengan kompatibilitas penuh sangat sulit. Pekerjaannya jauh melampaui sekadar mengganti algoritme hash.

Antarmuka, kumpulan kandidat, pemakaian angka acak, dan mekanisme permainan lama semuanya perlu diperiksa ulang, disesuaikan, dan dirawat dalam jangka panjang.

Menanggung biaya kompatibilitas dan perawatan sebesar itu demi ruang benih yang jauh lebih kecil dan mungkin sama sekali tak punya solusi untuk gabungan syarat ekstrem…

> **Menurut saya, manfaatnya sudah tak seberapa.**

Karena itu, RT2 kini memusatkan sebagian besar upaya pada versi setelahnya.

Ini tak berarti benih 0.107 tak berharga.

Hanya saja, bagi alat yang tujuannya makin mengarah pada

> **“membantu pemain menemukan benih yang sangat spesifik dengan kombinasi yang sangat ekstrem”,**

ruang benih yang lebih besar di versi baru itu sendiri merupakan bagian yang sangat penting.
