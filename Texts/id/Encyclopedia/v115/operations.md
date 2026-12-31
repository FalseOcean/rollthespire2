# Prediksi tindakan

Awalnya saya tak berniat membuat prediksi saat bermain. Belakangan, makin banyak hal yang ingin saya lihat saat bermain sendiri. Saya juga ingin menyambungkan pencarian benih, analisis, dan tindakan dalam permainan di satu mod. Akhirnya saya buat sendiri.

Saya sendiri mengaktifkan mode Lengkap. Mode Adil terinspirasi oleh cara Random Foreseer bekerja dan sebisa mungkin membatasi cakupan pada tindakan yang bisa dicoba berulang kali dengan menyimpan lalu memuat ulang permainan.

Pengaturan pemain tunggal dan multipemain bisa dibedakan. Pengaturan sebelum pembaruan dipertahankan untuk pemain tunggal. Untuk multipemain, awalnya nonaktif.

- **Nonaktif** menyembunyikan pratinjau hasil tindakan.
- **Adil** hanya menampilkan tindakan yang bisa diulang di ruangan saat ini setelah memuat ulang. Dalam permainan multipemain, acuannya tuan rumah memuat ulang dan tim mencoba lagi. Misalnya, perebutan peti bisa diulang dengan suara yang sama. Prediksi ruangan berikutnya, jatuhnya ramuan setelah pertarungan, dan sejenisnya disembunyikan.
- **Lengkap** menampilkan pratinjau yang sudah didukung. Jika dipakai bersama Random Foreseer, penghapusan tampilan ganda otomatis juga memperhatikan fitur mana yang aktif di mod itu.

## Tindakan mana yang hasilnya ditampilkan?

Prediksi tindakan membaca keadaan permainan saat ini. Jika bertindak berurutan, pilihan sebelumnya sudah mengubah titik awal tindakan berikutnya. Lihat lagi berdasarkan keadaan baru. Bagian yang bisa dipastikan dapat ditampilkan lebih dulu. Efek lanjutan bergantung pada kemampuan model menanganinya.

Saya memprioritaskan hal yang membantu menentukan pilihan dan hasilnya relatif stabil. Untuk hal yang sangat mudah terganggu tetapi jarang memengaruhi keputusan, saya mempertimbangkan apakah manfaat prediksinya sepadan dengan tenaga yang dicurahkan. Lihat [[top-bar|prediksi bilah atas]] dan [[mods|mod]] untuk penjelasan terkait.
