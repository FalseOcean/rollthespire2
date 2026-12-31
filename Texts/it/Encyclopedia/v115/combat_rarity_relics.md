# Carte rare e reliquie che cambiano le ricompense di combattimento

Perché è così difficile vedere carte rare nei primi scontri normali? E perché dopo aver preso la Ruota della Preghiera cambiano anche le ricompense successive? Ogni volta che genera una carta come ricompensa normale, il gioco tiene conto della sua rarità per calcolare le probabilità della carta seguente.

## Il modificatore di rarità

| Parametro | A0–A6 | A7+ |
| --- | --- | --- |
| Probabilità di base di una rara negli scontri normali | 3% | 1,49% |
| Aumento per ogni carta non rara | +1 punto percentuale | +0,5 punti percentuali |
| Valore iniziale e ripristino dopo una rara | -5% | -5% |
| Limite massimo | +40% | +40% |

Per una normale carta ricompensa si estrae prima la rarità e poi la carta. La probabilità di una rara è la somma del valore di base e del modificatore attuale. Prendiamo A0. Subito dopo un ripristino, il 3% più il -5% dà un valore sotto zero. In un gruppo normale di tre carte non può uscire una rara. Ogni carta non rara generata aumenta il modificatore di 1 punto percentuale. Dopo tre carte, la successiva ha l’1% di probabilità di essere rara. Se la prima carta del gruppo è rara, per le altre due si applica subito il modificatore ripristinato, anche se salti l’intero gruppo senza prendere carte.

Le ricompense dei boss hanno regole proprie. I boss che danno carte come ricompensa di combattimento offrono direttamente carte rare e riportano il modificatore al -5%.

## {{relic-icon:PRAYER_WHEEL}} e Caramelle Durature

{{relic:PRAYER_WHEEL}} aggiunge un intero gruppo di tre carte dopo uno scontro con nemici normali. Il gruppo extra segue le regole degli scontri normali, continua a usare Rewards e continua a leggere e aggiornare il modificatore di rarità.

Quando si attiva, {{relic-icon:LASTING_CANDY}} aggiunge una carta Potere alla ricompensa di carte, portandole da tre a quattro. Negli scontri normali questa carta usa direttamente la probabilità di base di una rara, da A0 ad A6 è il 3% e ad A7+ è l’1,49%. Così, anche quando dalle tre carte normali non può ancora uscire una rara, il Potere delle caramelle ha una possibilità. Consuma Rewards ma, di qualunque rarità sia, lascia invariato il modificatore normale.

{{relic:WING_CHARM}} sceglie invece una carta fra quelle della ricompensa che possono ricevere l’incantamento Rapidità e la incanta. Se ce n’è almeno una adatta, la scelta usa il tuo flusso Rewards e le ricompense successive ripartono dalla nuova posizione.

## {{relic-icon:WHITE_BEAST_STATUE}} e la probabilità di ottenere pozioni

Negli scontri normali la probabilità di trovare una pozione parte dal 40%. Se non ne esce una al primo scontro, la volta dopo sale al 50%. Se ne esce una, scende al 30%. Anche nelle verifiche successive aumenta ogni volta che non trovi una pozione e diminuisce ogni volta che la trovi, di 10 punti percentuali per volta.

{{relic:WHITE_BEAST_STATUE}} assegna direttamente una pozione, saltando il tiro che ne decide la presenza e lasciando invariata la probabilità precedente. Restano da estrarre la rarità e la pozione specifica.

## Quali effetti considera RT2?

Guarda prima cosa hai effettivamente preso da Neow in quella partenza. Per esempio, potresti trovare {{relic-icon:SMALL_CAPSULE}} con il risultato {{relic:PRAYER_WHEEL}}, ottenere tramite {{relic-icon:NEOWS_BONES}} una {{relic-icon:LARGE_CAPSULE}} da cui esce {{relic:LASTING_CANDY}} oppure trovare {{relic:WHITE_BEAST_STATUE}} in una capsula.

La ricerca integra nella sequenza delle ricompense gli effetti già modellati delle reliquie che possiedi davvero alla partenza. Per esempio, in singolo, anche se non specifichi il contenuto della capsula, se ne esce la Ruota della Preghiera il calcolo include il gruppo di carte extra. Quando l’effetto della partenza sulle ricompense è incerto, i risultati interessati restano non verificati. Per gli effetti che scattano appena ottieni una reliquia vedi [[neow-capsule]].

Se chiedi solo che la Ruota della Preghiera occupi un posto nella sequenza futura delle reliquie, stai cercando un’occasione per ottenerla più avanti. Le ricompense dei primi scontri si calcolano ancora in base alle reliquie che possiedi davvero all’inizio.

## Le condizioni di {{card:THE_HUNT}} in combattimento

Anche {{card:THE_HUNT}} aggiunge un gruppo di tre carte quando uccide un nemico e attiva il proprio effetto. Le regole per generare il gruppo sono note, ma l’attivazione dipende da quello che succede nello scontro. Devi pescare la carta, giocarla e dare il colpo di grazia. Per la ricerca delle ricompense di combattimento RT2 presume che questa ricompensa extra non sia ancora scattata.
