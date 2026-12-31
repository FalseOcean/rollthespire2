# Kemunculan Event dalam antrean dan saat bermain

Memprediksi antrean Event tiap Babak dari sebuah benih relatif murah dan sangat berguna. Begitu pertanyaannya menjadi “Bisakah saya menjumpai Event tertentu di tanda tanya pertama?”, perhitungan dan penilaiannya berbeda. Tanda tanya itu harus menjadi ruang Event dulu. Permainan juga melewati Event dalam antrean yang saat itu tak memenuhi syarat atau sudah dikunjungi. Jadi, urutan ke-N di antrean belum tentu Event yang kamu temui di tanda tanya ke-N.

Rute juga berpengaruh. Ada rute tanpa tanda tanya, ada yang hanya punya sedikit. Event yang ada di antrean belum tentu bisa dijumpai lewat sembarang rute. Untuk Event yang dipengaruhi pengalaman sebelumnya, kita juga perlu tahu syarat seperti emas, HP, dan dek ketika tiba, serta Event mana saja yang sudah dikunjungi. Memasukkan semuanya ke pencarian benih berkecepatan tinggi menambah beban perhitungan tersendiri.

Karena itu, untuk mengetahui Event tertentu, saya memilih menyediakan informasi antrean di penyaring benih. Penyaring menyusun ulang urutan kandidat sesuai konfigurasi saat ini, memperhitungkan posisi Event dari pilihan awal terkait, dan menyingkirkan entri yang sudah pasti tidak memenuhi syarat tetap. Kamu masih perlu menilai syarat yang bergantung pada keadaan mendatang. Menurut saya, informasi ini sudah cukup membantu pemain mencari peluang. Untuk memastikan bisa menjumpainya, tetap lihat peta dan jalannya permainan. Tiap Babak punya antrean sendiri. Sekalipun ada daftar kandidat bersama lintas Babak, antreannya tetap terpisah.

## Saring dulu jenis ruangan tanda tanya

Kadang kamu tak harus menjumpai Event tertentu. Kamu hanya ingin beberapa tanda tanya pertama tidak menjadi pertarungan atau peti. Untuk itu, di halaman Event kamu bisa meminta **1, 2, atau 3 tanda tanya pertama di Babak pertama semuanya menjadi ruang Event**.

Perhitungan mengikuti urutan masuk tanda tanya dan mengabaikan pembatasan jenis ruangan akibat Toko yang bersebelahan. {{relic:JUZU_BRACELET}} hanya dianggap dimiliki jika kamu secara khusus meminta mendapatkannya di awal. Dalam permainan multipemain, cukup satu pemain di posisi mana pun yang menyatakannya. Perolehan atau kehilangan pusaka itu di tengah jalan tak disimulasikan.

Saat berganti Babak, peluang jenis ruangan dihitung dari awal. Namun, alur acak tanda tanya melanjutkan posisi terakhir Babak sebelumnya. Ruangan yang muncul di Babak kedua dan ketiga masih bergantung pada jumlah tanda tanya yang sudah kamu masuki. Karena itu, saya hanya menyediakan syarat ini untuk Babak pertama. Setelah mendapat benih, kamu bisa memilih rute Babak sebelumnya di [[map|peta]] lalu melihat hasilnya.

Yang dijawab di sini adalah “Tanda tanya ini mula-mula menjadi ruangan apa?” Cukup tidaknya tanda tanya di peta dan bisa tidaknya kamu menjumpai Event incaran saat tiba tetap perlu dinilai berdasarkan rute dan syarat Event.

Lihat [[events|Event]] untuk penyaringan Event dan [[map|peta]] untuk cara memakai peta dalam informasi benih.
