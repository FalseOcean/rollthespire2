# Quali eventi incontrerai davvero?

Prevedere la sequenza degli eventi di ogni atto di un seme costa relativamente poco ed è molto utile. Ma chiedersi «Posso trovare un certo evento al primo punto interrogativo?» richiede calcoli e valutazioni diversi. Il punto interrogativo deve prima diventare una stanza evento. Poi il gioco salta gli eventi della sequenza per cui in quel momento mancano i requisiti e quelli già visitati. Perciò l’evento in posizione N nella sequenza non corrisponde necessariamente a quello del punto interrogativo numero N.

Conta anche il percorso. Alcuni percorsi non hanno punti interrogativi, altri ne hanno pochi. Un evento presente nella sequenza potrebbe essere irraggiungibile per la strada che hai scelto. Per gli eventi influenzati da ciò che è successo prima servono inoltre l’oro, i punti vita, il mazzo e gli altri requisiti all’arrivo, oltre agli eventi già visitati. Includere tutto questo in una ricerca veloce richiederebbe altri calcoli.

Per identificare gli eventi ho quindi scelto di mostrare la sequenza nella ricerca dei semi. RT2 ricostruisce l’ordine dei candidati per la configurazione attuale, tiene conto della posizione nella sequenza per la partenza scelta ed esclude le voci già certamente impossibili per requisiti fissi. I requisiti che dipendono dallo stato futuro rimangono da valutare da parte tua. Credo che queste informazioni bastino per individuare le occasioni utili. Per vedere se potrai davvero coglierle dovrai considerare la mappa e lo svolgimento della partita. Ogni atto ha la propria sequenza, anche quando più atti condividono alcuni candidati.

## Prima filtra il tipo di stanza dei punti interrogativi

A volte, più che la certezza di un evento specifico, ti interessa evitare che i primi punti interrogativi diventino scontri o forzieri. Nella pagina degli eventi puoi chiedere che **il 1° punto interrogativo, i primi 2 o i primi 3 del primo atto siano tutti stanze evento**.

Il calcolo segue l’ordine in cui entri nei punti interrogativi e ignora i vincoli sul tipo di stanza dovuti ai negozi adiacenti. Si considera in tuo possesso {{relic:JUZU_BRACELET}} solo se ne hai richiesto esplicitamente l’acquisizione alla partenza. In multigiocatore basta che lo abbia fatto un partecipante. Il calcolo non simula l’acquisizione o la perdita della reliquia lungo la strada.

A ogni cambio di atto le probabilità dei tipi di stanza ripartono da capo, ma il flusso casuale dei punti interrogativi prosegue dalla posizione raggiunta nell’atto precedente. Le stanze del secondo e del terzo atto dipendono quindi anche da quanti punti interrogativi hai visitato prima. Per questo ho reso disponibile il filtro solo per il primo atto. Una volta ottenuto il seme, puoi scegliere i percorsi degli atti precedenti sulla [[map|mappa]] e vedere cosa succede.

Il filtro risponde alla domanda «Che tipo di stanza diventerà il punto interrogativo?». Per sapere se la mappa ha abbastanza punti interrogativi e se troverai l’evento preciso che cerchi, devi ancora valutare il percorso e i requisiti dell’evento.

Per la ricerca degli eventi vedi [[events|eventi]], per usare la mappa nelle info del seme vedi [[map|mappa]].
