# Hasil Toko mana yang mudah berubah?

Shops biasanya lebih mudah diprediksi berdasarkan jumlah kunjungan Toko dibandingkan Rewards. Namun, Shops juga dipakai di luar pembuatan stok awal Toko biasa. Jadi, saat saya menyebut kartu Tak-Berwarna “bisa diprediksi dengan stabil”, ada satu asumsi yang tetap berlaku. Di antara kunjungan Toko itu tak ada proses tambahan yang memajukan Shops.

## Sebelum Pedagang palsu menjual apa pun, harga sudah dihitung

Enam pusaka palsu milik Pedagang palsu dipilih dari kumpulan pusaka palsu dengan alur acak Event sendiri tanpa mengambil dari kantong pusaka Toko pemain. Namun, saat barang ini dibuat, variasi harga tiap barang memakai alur Shops pemain.

Jadi, setelah menjumpai Pedagang palsu, meski tak membeli apa pun, Toko biasa berikutnya bisa membaca angka acak di posisi berbeda sehingga kartu Tak-Berwarna yang diprediksi sebelumnya berubah. Membuat keenam barang ini mudah. Bagian tersulitnya adalah memastikan apakah Pedagang palsu muncul di rute yang benar-benar kamu pilih. Filter Toko saat ini belum mereka ulang riwayat tersebut untuk tiap benih.

## Pengisian stok oleh Sang Kurir terus memajukan Shops

{{relic-icon:THE_COURIER}} mengisi kembali posisi barang setelah dibeli. Diskon itu sendiri tak perlu angka acak, tetapi identitas atau harga barang baru masih harus dibuat. Sekalipun yang kamu beli bukan kartu Tak-Berwarna, pengisian stok memajukan Shops dan memengaruhi kartu Tak-Berwarna di Toko berikutnya.

Di sini kita perlu membedakan “mengisi kembali posisi pusaka” dan “menambahkan satu lagi pusaka khusus Toko”. Setelah pusaka khusus Toko dibeli, posisinya bisa terisi lagi, tetapi pusaka pengganti mengundi ulang tingkat Biasa, Tidak Biasa, atau Langka. **Kelangkaan khusus Toko tidak diundi lagi**. Jadi, dengan Sang Kurir, membeli berkali-kali di Toko yang sama tak akan terus mengeluarkan pusaka khusus Toko berikutnya.

Pedagang palsu tak mengambil dari kantong pusaka khusus Toko. Pengisian stok Sang Kurir juga tak mengambil lagi dari kantong ini. Dengan dua pengaruh ini, pusaka khusus awal tiap Toko biasa tetap berpasangan satu per satu dengan urutan kunjungan. Untuk mekanisme lain yang langsung mengeluarkan pusaka atau mengubah kelayakan penjualan, lihat [[relic-shop-consumption]]. Untuk kantong bersama terpisah yang dipakai peti, lihat [[relic-chests]].

## Asumsi penyaringan yang saya pakai

Untuk memperhitungkan Pedagang palsu dan pengisian stok sekaligus, perlu diketahui apakah Event itu benar-benar muncul, apakah kamu mendapat Sang Kurir, apa yang dibeli, dan berapa kali stok diisi ulang. Semua ini kebutuhan pemain yang wajar, tetapi filter Toko saat ini belum menerimanya sebagai masukan rute.

Karena itu, pencarian kartu Tak-Berwarna saat ini menghitung dengan asumsi **stok awal Toko biasa dibuat berurutan tanpa pemakaian Shops tambahan di antaranya.** Dengan asumsi ini, hubungan kartu Tak-Berwarna dan urutan kunjungan stabil. Jika proses tadi terjadi saat bermain, hasil selanjutnya perlu dinilai ulang. Pusaka khusus Toko biasanya lebih stabil lagi. Itu pula alasan saya memisahkannya dari urutan pusaka umum ke halaman Toko. Lihat [[shop]] untuk letak filter dan penomorannya.
