# Bos dan variasi Babak

> Acuan mekanisme permainan ini adalah Slay the Spire 2 Beta 0.115.0

RT2 bisa menyaring variasi Babak pertama, Bos tiap Babak, serta pasangan Bos beserta urutannya di Babak terakhir A10. Semua ini ditentukan saat permainan dimulai, jadi kamu tak perlu menunggu sampai ke ruang Bos untuk mengetahuinya.

## Variasi Babak dan catatan penemuan

| Posisi | Variasi |
| --- | --- |
| Babak pertama | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| Babak kedua | {{act:HIVE}} |
| Babak ketiga | {{act:GLORY}} |

Pada 0.115.0, hanya Babak pertama yang punya variasi acak. Tiap variasi punya musuh, Event, Bos, dan isi dunia lainnya sendiri.

Permainan mengambil dulu kandidat Babak pertama yang sudah terbuka. Jika semua konten sudah terbuka dan kedua variasi sudah ditemukan, peluang {{act:OVERGROWTH}} dan {{act:UNDERDOCKS}} masing-masing 1/2.

Dalam permainan pemain tunggal, Babak selain bawaan yang sudah terbuka tetapi belum ditemukan mendapat prioritas. Jadi, begitu {{act:UNDERDOCKS}} terbuka, permainan mungkin langsung memilihnya. Setelah tercatat sudah ditemukan, pengacakan kembali normal. Kalau Babak pertama sudah ditentukan di pengaturan awal, pilihan itulah yang dipakai.

## Daftar Bos tiap variasi

### {{act:OVERGROWTH}}

- {{encounter:VANTOM_BOSS}}
- {{encounter:CEREMONIAL_BEAST_BOSS}}
- {{encounter:THE_KIN_BOSS}}

### {{act:UNDERDOCKS}}

- {{encounter:WATERFALL_GIANT_BOSS}}
- {{encounter:SOUL_FYSH_BOSS}}
- {{encounter:LAGAVULIN_MATRIARCH_BOSS}}

### {{act:HIVE}}

- {{encounter:THE_INSATIABLE_BOSS}}
- {{encounter:KNOWLEDGE_DEMON_BOSS}}
- {{encounter:KAISER_CRAB_BOSS}}

### {{act:GLORY}}

- {{encounter:QUEEN_BOSS}}
- {{encounter:TEST_SUBJECT_BOSS}}
- {{encounter:AEONGLASS_BOSS}}

Biasanya satu Bos dipilih dari tiga Bos di daftar Babak yang bersangkutan dengan peluang masing-masing 1/3. {{encounter:WATERFALL_GIANT_BOSS}} milik {{act:UNDERDOCKS}}, jadi tak bisa dipasangkan dengan {{act:OVERGROWTH}}.

Undian Bos, Event, pertemuan biasa, Elit, dan lainnya memakai urutan angka acak dunia yang sama dan terus maju. Jika variasi berubah, daftar kandidat dan langkah pembentukan dunia sebelumnya juga ikut berubah. RT2 menentukan variasi yang sebenarnya dulu, lalu mengulang pembentukan dunia untuk variasi itu guna mengetahui siapa Bosnya.

## Bos Ganda di A10

Di Babak terakhir A10, Bos pertama dipilih seperti biasa. Bos kedua dipilih dari dua yang tersisa, jadi keduanya pasti berbeda.

Misalnya, di {{act:GLORY}}, peluang dasar untuk urutan {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} adalah **1/3 × 1/2 = 1/6**. Urutan berpengaruh. Di RT2 kamu bisa menentukan Bos pertama dan kedua secara terpisah, juga menyaring syarat Bos bersama variasi Babak.

## Di pertarungan keberapa musuh kuat pertama muncul?

Di analisis benih, urutan pertarungan biasa dan Elit bisa dilihat terpisah. Beberapa pertarungan biasa pertama berisi musuh lemah. Di {{act:UNDERDOCKS}}, musuh kuat pertama ada di urutan keempat pertarungan biasa, sedangkan di {{act:HIVE}} sudah ada di urutan ketiga. Tanda tanya yang ternyata berisi pertarungan biasa juga memajukan urutan satu langkah. Kalau terus menghindari musuh, beberapa kelompok di urutan belakang mungkin tak kamu temui sepanjang Babak.
