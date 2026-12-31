# Cukup satu rute atau harus semua rute?

“Carikan saya satu rute untuk melawan 5 Elit” berbeda dengan “Ke mana pun saya pergi, saya ingin melewati paling banyak 1 api unggun dan 3 Elit”. Yang pertama cukup menemukan satu rute, yang kedua harus memeriksa setiap rute. Yang dihitung di sini adalah rute lengkap dari titik awal sampai Bos. 5 Elit ini boleh tersebar sepanjang jalan.

## Minimum, maksimum, dan arah perbandingan

**Jumlah terjamin (Guaranteed)** adalah nilai terkecil di antara semua rute lengkap. **Maksimum terjangkau (Reachable Max)** adalah nilai terbesarnya. Setelah dipasangkan dengan “setidaknya” atau “paling banyak”, barulah jelas apakah syaratnya berlaku untuk satu rute atau semua rute.

| Syarat | Arti sebenarnya |
| --- | --- |
| `Jumlah terjamin ≥ K` | Semua rute melewati setidaknya K titik yang ditentukan |
| `Jumlah terjamin ≤ K` | Ada satu rute yang melewati paling banyak K titik yang ditentukan |
| `Maksimum terjangkau ≥ K` | Ada satu rute yang melewati setidaknya K titik yang ditentukan |
| `Maksimum terjangkau ≤ K` | Semua rute melewati paling banyak K titik yang ditentukan |

Untuk rute 5 Elit, atur “Maksimum terjangkau Elit setidaknya 5”. Agar ke mana pun kamu pergi selalu ada paling banyak 1 api unggun dan 3 Elit, batasi maksimum terjangkau keduanya masing-masing paling banyak 1 dan 3.

Dalam mode sehari-hari, kamu bisa memilih satu target jumlah per Babak, yaitu minimal berapa Elit, api unggun, atau tanda tanya di satu rute. “Ketiga Babak” menjumlahkan maksimum terjangkau titik sejenis di ketiga Babak pada benih yang sama. Ini bisa dipakai bersama target per Babak.

## Beberapa jenis ruangan harus ada di rute yang sama

Satu peta mungkin punya rute dengan 5 Elit dan rute lain dengan 4 api unggun. Meski kedua maksimum terjangkau memenuhi target, masih perlu diperiksa apakah keduanya bisa dilewati bersama. Untuk menempatkan syarat di rute yang sama, pilih satu Babak dan buka “Gambar lanjutan”. Rute yang dibagi dalam kelompok menjadi sasaran Babak itu. Sifat peta tetap bisa disaring bersamaan.

Misalnya saya ingin mengunjungi satu Toko, melawan dua Elit, lalu ke api unggun. Urutan Toko dan Elit tak penting bagi saya. Seret satu titik Toko dan dua titik Elit, lingkupi ketiganya dalam satu kelompok, lalu tempatkan api unggun sendiri di belakangnya. Hanya setelah ketiga ruangan kelompok pertama dilewati, api unggun sesudahnya bisa memenuhi kelompok kedua. Pertarungan biasa, tanda tanya, atau ruangan lain boleh menyela di antaranya. Dua Elit harus memakai dua titik berbeda. Pertarungan biasa tetap di awal dan api unggun tetap sebelum Bos tak ikut memenuhi titik yang digambar sendiri. Peti tak ikut dalam urutan. Saat ada kecocokan, kamu bisa melihat rute yang memenuhi syarat itu di hasil.

## Pertarungan biasa yang wajib dilewati di awal

Sifat ini menghitung berapa pertarungan biasa beruntun yang tak bisa dihindari di awal. Nilai 6 berarti cabang mana pun yang kamu pilih di awal, kamu harus melewati enam ruang pertarungan biasa dulu. Begitu muncul jenis ruangan lain untuk pertama kalinya di rute, rangkaian pertarungan itu berakhir.
