# Hadiah pertarungan, kartu Langka, dan pusaka yang mengubah hadiah

Mengapa kartu Langka sulit muncul di beberapa pertarungan biasa pertama? Mengapa hadiah berikutnya ikut berubah setelah kamu mendapat Pilar Mantra? Setiap kali membuat satu kartu hadiah biasa, permainan memperhitungkan kelangkaan kartu itu dalam peluang kartu berikutnya.

## Penyesuaian kelangkaan

| Parameter | A0–A6 | A7+ |
| --- | --- | --- |
| Peluang dasar kartu Langka di pertarungan biasa | 3% | 1.49% |
| Tambahan tiap kartu selain Langka | +1 poin persentase | +0.5 poin persentase |
| Nilai awal / nilai setelah muncul kartu Langka | -5% | -5% |
| Batas atas penyesuaian | +40% | +40% |

Untuk kartu hadiah biasa, kelangkaannya diundi dulu, baru identitas kartunya. Peluang kartu Langka adalah nilai dasar ditambah penyesuaian saat itu. Misalnya di A0, begitu penyesuaian diatur ulang, 3% ditambah -5% masih di bawah nol. Tak satu pun dari tiga kartu hadiah biasa pertama bisa Langka. Tiap kartu selain Langka menaikkan penyesuaian 1 poin persentase. Setelah tiga kartu, peluang kartu berikutnya Langka menjadi 1%. Bila kartu pertama suatu kelompok Langka, dua berikutnya langsung memakai penyesuaian yang sudah diatur ulang, sekalipun kamu melewati kelompok itu tanpa mengambil kartu.

Hadiah Bos punya aturan sendiri. Bos yang memberikan hadiah kartu pertarungan langsung memberi kartu Langka dan juga mengatur ulang penyesuaian ke -5%.

## {{relic-icon:PRAYER_WHEEL}} dan Permen Tahan Lama

{{relic:PRAYER_WHEEL}} memberi tambahan satu kelompok penuh berisi tiga kartu setelah melawan musuh biasa. Kelompok tambahan mengikuti aturan pertarungan biasa, melanjutkan pemakaian Rewards, serta terus membaca dan memperbarui penyesuaian kelangkaan.

Saat terpicu, {{relic-icon:LASTING_CANDY}} menambahkan satu kartu Kuasa ke hadiah kartu sehingga tiga kartu menjadi empat. Dalam pertarungan biasa, kartu ini langsung memakai peluang dasar Langka, yaitu 3% di A0–A6 dan 1.49% di A7+. Jadi, saat ketiga kartu biasa belum bisa Langka, kartu Kuasa dari permen masih punya peluang. Kartu ini memakai Rewards, tetapi apa pun kelangkaannya, penyesuaian kelangkaan biasa tetap sama.

{{relic:WING_CHARM}} memilih satu kartu hadiah yang cocok untuk diberi efek Cepat. Selama ada kartu yang cocok, pemilihan ini memakai Rewards milikmu. Perhitungan hadiah selanjutnya berlanjut dari posisi baru.

## {{relic-icon:WHITE_BEAST_STATUE}} dan peluang ramuan

Peluang ramuan di pertarungan biasa dimulai dari 40%. Kalau di pertarungan pertama tidak muncul, peluang berikutnya menjadi 50%. Kalau muncul, peluang berikutnya menjadi 30%. Begitu pula setiap kali diperiksa sesudahnya, naik jika tidak muncul dan turun jika muncul, masing-masing 10 poin persentase.

{{relic:WHITE_BEAST_STATUE}} langsung memberi hadiah ramuan. Undian muncul atau tidak dilewati dan peluang semula tetap sama. Kelangkaan dan identitas ramuan tetap harus diundi sesudahnya.

## Efek mana yang ikut dihitung RT2?

Lihat dulu apa yang benar-benar kamu dapat dari pilihan awal di Neow. Misalnya, {{relic-icon:SMALL_CAPSULE}} memberimu {{relic:PRAYER_WHEEL}}, lewat {{relic-icon:NEOWS_BONES}} kamu mendapat {{relic-icon:LARGE_CAPSULE}} lalu memperoleh {{relic:LASTING_CANDY}}, atau kapsul memberimu {{relic:WHITE_BEAST_STATUE}}.

Pencarian benih memasukkan efek kepemilikan yang sudah dimodelkan dari pusaka yang benar-benar didapat sejak awal ke urutan hadiah. Misalnya dalam pencarian pemain tunggal, meski kamu tak menentukan isi kapsul, jika ternyata isinya Pilar Mantra, kelompok kartu tambahan dari Pilar Mantra tetap dihitung. Jika pengaruh pilihan awal terhadap hadiah belum bisa dipastikan, hasil terkait tetap belum terkonfirmasi. Untuk efek yang terpicu begitu pusaka diambil, lihat [[neow-capsule]].

Kalau kamu hanya meminta Pilar Mantra ada dalam antrean pusaka mendatang, yang dimaksud adalah kesempatan memperolehnya nanti. Hadiah beberapa pertarungan pertama tetap dihitung berdasarkan pusaka yang benar-benar kamu pegang sejak awal.

## Syarat {{card:THE_HUNT}} dalam pertarungan

Jika {{card:THE_HUNT}} membunuh musuh dan memicu efeknya, ada tambahan satu kelompok berisi tiga kartu. Aturan pembuatan kelompok ini sudah pasti, tetapi terpicu atau tidaknya bergantung pada apakah kamu menarik, memainkan, dan berhasil membunuh musuh dengan kartu itu saat bertarung. Filter hadiah pertarungan RT2 menghitung dengan asumsi hadiah tambahan ini belum terjadi.
