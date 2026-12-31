# Percorsi sulla mappa, ne basta uno o devono valere tutti?

«Voglio un percorso con 5 élite» e «Qualunque strada prenda, voglio al massimo 1 falò e 3 élite» sono due richieste diverse. Per la prima basta trovare una strada, per la seconda occorre controllarle tutte. Qui si contano i percorsi completi dalla partenza al boss. Le 5 élite possono essere sparse lungo il tragitto.

## Minimo, massimo e verso del confronto

La **quantità garantita (Guaranteed)** è il valore minimo fra tutti i percorsi completi. Il **massimo raggiungibile (Reachable Max)** è il valore massimo. Solo abbinando «almeno» o «al massimo» si stabilisce se la richiesta valga per un percorso o per tutti.

| Condizione | Significato |
| --- | --- |
| `Quantità garantita ≥ K` | Tutti i percorsi passano per almeno K nodi del tipo indicato |
| `Quantità garantita ≤ K` | Esiste un percorso che passa per al massimo K nodi del tipo indicato |
| `Massimo raggiungibile ≥ K` | Esiste un percorso che passa per almeno K nodi del tipo indicato |
| `Massimo raggiungibile ≤ K` | Tutti i percorsi passano per al massimo K nodi del tipo indicato |

Per un percorso con 5 élite puoi chiedere che il massimo raggiungibile di élite sia almeno 5. Per limitare ogni percorso a 1 falò e 3 élite, imposta i rispettivi massimi raggiungibili ad al massimo 1 e al massimo 3.

Nella modalità quotidiana puoi scegliere per ogni atto un obiettivo numerico per il percorso, indicando un minimo di élite, falò o punti interrogativi. «Totale dei tre atti» somma i massimi raggiungibili per lo stesso tipo di nodo nei tre atti dello stesso seme. Puoi usarlo insieme agli obiettivi per atto.

## Più tipi di stanza sullo stesso percorso

Una mappa può avere un percorso con 5 élite e un altro con 4 falò. Anche se entrambi i massimi raggiungibili bastano, resta da vedere se puoi incontrare i due tipi di stanza insieme. Per applicare le richieste alla stessa strada, scegli un atto e apri «Disegno avanzato». Il percorso diviso in gruppi diventa l’obiettivo di quell’atto e puoi continuare a filtrare anche le proprietà della mappa.

Per esempio, voglio visitare un negozio e affrontare due élite prima di andare a un falò, ma mi è indifferente se viene prima il negozio o le élite. Trascino il negozio e i due nodi élite, li racchiudo in un gruppo e poi metto il falò da solo più avanti. Solo dopo aver visitato tutte e tre le stanze del primo gruppo posso usare un falò successivo per soddisfare il secondo. In mezzo possono esserci scontri normali, punti interrogativi e altre stanze. Per le due élite servono due nodi distinti. Lo scontro normale fisso all’inizio e il falò fisso prima del boss non coprono i nodi disegnati a mano. I forzieri non partecipano all’ordine. Nei risultati trovati puoi vedere il percorso che soddisfa queste condizioni.

## Scontri normali iniziali obbligati

Questa proprietà conta gli scontri normali consecutivi che non puoi evitare all’inizio. Un valore di 6 significa che, qualunque ramo tu scelga alla partenza, devi attraversare prima sei stanze di scontri normali. La sequenza finisce appena lungo il percorso compare una stanza di altro tipo.
