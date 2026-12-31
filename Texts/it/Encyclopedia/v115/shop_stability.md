# Quali risultati dei negozi cambiano più facilmente?

Di solito è più facile fare previsioni in base al numero di visite con Shops che con Rewards. Ma Shops viene usato anche al di fuori della generazione dell’inventario iniziale dei negozi normali. Quindi, quando dico che le carte incolori sono «prevedibili con stabilità», c’è un presupposto. Fra questi negozi nulla deve far avanzare ulteriormente Shops.

## Il falso mercante ha già calcolato i prezzi prima di vendere

Il falso mercante sceglie le sei reliquie false dalla raccolta delle reliquie false con il flusso casuale dell’evento. Non attinge al sacchetto delle reliquie del negozio del giocatore. Però, quando genera gli articoli, la variazione del prezzo di ciascuno usa il flusso Shops del giocatore.

Dopo l’incontro con il falso mercante, quindi, anche se non compri nulla, il prossimo negozio normale potrebbe leggere i numeri casuali da una posizione diversa e le carte incolori previste in precedenza potrebbero cambiare. La parte difficile, più che generare quei sei articoli, è stabilire se incontrerai il falso mercante sul percorso che sceglierai davvero. Il filtro dei negozi attualmente non ricostruisce questa storia per ogni seme.

## I rifornimenti del Corriere fanno avanzare ancora Shops

Con {{relic-icon:THE_COURIER}}, quando compri un articolo il posto viene rifornito. Lo sconto di per sé non richiede numeri casuali, ma bisogna ancora generare l’identità o il prezzo del nuovo articolo. Anche se compri qualcosa di diverso da una carta incolore, il rifornimento fa avanzare Shops e influisce sulle carte incolori dei negozi successivi.

Qui è importante distinguere fra «rifornire un posto per le reliquie» e «aggiungere un’altra reliquia esclusiva del negozio». Dopo che compri la reliquia esclusiva, il suo posto può essere rifornito, ma per la nuova reliquia si estrae di nuovo la rarità fra comune, non comune e rara. **La rarità esclusiva del negozio non viene estratta di nuovo.** Quindi, nemmeno continuando a comprare nello stesso negozio con il Corriere puoi fargli prelevare le reliquie esclusive successive.

Il falso mercante non attinge al sacchetto delle esclusive e neppure i rifornimenti del Corriere continuano a prelevare da quel sacchetto. Anche con questi due effetti, la reliquia esclusiva iniziale di ciascun negozio normale continua a corrispondere al numero della visita. Per altre meccaniche che rimuovono direttamente reliquie o ne cambiano l’idoneità alla vendita vedi [[relic-shop-consumption]]. Per il sacchetto condiviso separato dei forzieri vedi [[relic-chests]].

## I presupposti che uso per la ricerca

Per includere sia il falso mercante sia i rifornimenti dovremmo sapere se l’evento è comparso davvero, se hai ottenuto Il Corriere, cosa hai comprato e quante volte è stato rifornito il negozio. Sono tutte richieste ragionevoli, ma per ora il filtro dei negozi non chiede questi dati sul percorso.

Quindi, per le carte incolori il calcolo attuale prevede che **si generino in ordine gli inventari iniziali dei negozi normali, senza altri consumi di Shops nel mezzo**. A questa condizione le carte incolori corrispondono stabilmente al numero di visite. Se in partita si verificano i processi descritti sopra, occorre rivalutare i risultati successivi. Le reliquie esclusive del negozio di solito sono più stabili. Proprio per questo le ho separate dalla sequenza generale delle reliquie e messe nella pagina dei negozi. Per l’accesso e la numerazione vedi [[shop]].
