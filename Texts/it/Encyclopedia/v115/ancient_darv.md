# Darv, l’assegnazione agli atti e le reliquie offerte

Nel gioco base 0.115.0 Darv è l’unico Antico del gruppo condiviso fra gli atti. Può comparire nel secondo o nel terzo atto. **Essere assegnato a un atto lo rende solo uno dei candidati di quell’atto. Non garantisce che tu lo incontri.** Le probabilità qui sotto presuppongono il gioco base con tutto sbloccato. Vedi [[default-environment]].

## Dopo l’assegnazione bisogna ancora estrarre l’Antico

Quando genera il mondo, il gioco elabora in ordine il secondo e il terzo atto. Prima decide se assegnare Darv al secondo. Se non lo fa, decide se assegnarlo al terzo. Una volta assegnato, Darv esce dal gruppo condiviso e non può più entrare negli atti successivi.

| Esito | Probabilità di assegnazione | Probabilità di incontrarlo |
| --- | --- | --- |
| Secondo atto | 1/2 | circa 1/8 |
| Terzo atto | 1/4 | circa 1/16 |
| Nessuno dei due atti | 1/4 | — |

Se per esempio viene assegnato al secondo atto, Darv forma con Orobas, Pael e Tezcatara una rosa di quattro candidati. Fra questi si estrae l’Antico che incontrerai davvero.

## Le reliquie dei due atti

I due atti hanno in comune sette candidate di partenza.

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

{{relic:PANDORAS_BOX}} non è disponibile se un modificatore di gioco svuota il mazzo del giocatore.

Nel secondo atto si aggiungono {{relic:ECTOPLASM}}, {{relic:SOZU}}, {{relic:PHILOSOPHERS_STONE}} e {{relic:VELVET_CHOKER}}, per un totale abituale di **11 candidate ordinarie**. Nel terzo atto spariscono {{relic:ECTOPLASM}} e {{relic:SOZU}}, mentre restano {{relic:PHILOSOPHERS_STONE}} e {{relic:VELVET_CHOKER}}. Di solito le candidate sono **9**.

## La mescolata e la variante con {{relic:DUSTY_TOME}}

Il gioco sceglie prima una reliquia per ciascun gruppo di candidate e poi mescola quelle ottenute. Nel gioco base ogni gruppo contiene una sola reliquia, ma la scelta casuale avviene comunque e fa avanzare il generatore di numeri casuali dell’evento di Darv. Nella previsione non si possono saltare queste chiamate.

A quel punto ci sono due esiti equiprobabili. Il gioco può **tenere le prime tre reliquie** oppure **tenere le prime due e aggiungere {{relic:DUSTY_TOME}} in terza posizione**. {{relic:DUSTY_TOME}} resta fuori dalla mescolata ordinaria e ha direttamente una probabilità di **1/2**. Può comparire insieme a due reliquie ordinarie specifiche, senza spazio per una terza.

Con n candidate ordinarie ammesse, la probabilità di vederne una specifica è la media delle due varianti, **(3/n + 2/n) ÷ 2 = 5/(2n)**. Con le impostazioni predefinite è quindi circa il **22,7%** nel secondo atto e il **27,8%** nel terzo. Se si escludono candidate come {{relic:PANDORAS_BOX}}, occorre rifare il calcolo.

## Cosa può verificare RT2

Puoi specificare in quale atto incontrare Darv e chiedere che offra una reliquia o più reliquie insieme. Quando {{relic:DUSTY_TOME}} entra nell’offerta, il gioco ne prepara anche il contenuto usando il generatore delle ricompense del giocatore attuale (Rewards RNG) e le carte antiche ammesse. **Cercare il tomo fra le proposte non equivale a cercare le carte al suo interno.** Per il principio comune della casualità vedi [[why-predictable]], per la distinzione fra identità, requisiti e offerte vedi [[ancient]].

Se scegli {{relic:ASTROLABE}} o {{relic:PANDORAS_BOX}}, puoi anche specificare il risultato delle trasformazioni. Per capire come influiscono i bersagli, il numero di carte e le trasformazioni precedenti vedi [[transform|combinazioni di trasformazioni]].
