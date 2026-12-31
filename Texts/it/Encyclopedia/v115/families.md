# Le famiglie riuniscono i calcoli collegati fra loro

Il mio obiettivo a lungo termine è che qualunque richiesta di un seme che un giocatore sappia descrivere possa un giorno essere soddisfatta in modo efficiente, corretto e comodo. Per questo cerco di organizzare le richieste in condizioni precise, per poi tradurle in calcoli di ricerca eseguibili ad alta velocità. Per arrivarci bisogna seguire nel tempo le meccaniche del gioco e i bisogni di chi gioca, continuando a mantenere, completare e ottimizzare il programma. Le famiglie sono un modo per organizzare questi calcoli e avvicinarci poco alla volta all’obiettivo.

## Un seme, tante domande diverse

Potresti volere una certa reliquia alla partenza, una carta precisa nei primi scontri, un determinato risultato da un evento e una mappa adatta a te. Tutte queste richieste insieme formano una ricerca di semi.

A partire dal seme, il programma ricostruisce i processi casuali necessari per rispondere alle domande. Per alcuni risultati basta un’estrazione, per altri bisogna generare più ricompense di seguito, per altri ancora mescolare o scorrere i candidati. Per la mappa occorre anche generare e organizzare i percorsi. Cambiano sia il modo di calcolare i risultati sia il costo.

Alcuni di questi lavori sono strettamente collegati. Si possono preparare insieme i presupposti, far proseguire lo stato di un generatore o verificare più obiettivi con lo stesso calcolo. Riunisco queste osservazioni e i calcoli collegati in una famiglia per elaborarli insieme.

Per definire le famiglie tengo conto dei presupposti comuni, dei numeri casuali consumati, del costo di calcolo e del significato concreto nel gioco. Le sezioni dell’interfaccia possono quindi non corrispondere una a una alle famiglie. Per esempio, le proposte di Neow, il contenuto delle capsule e il totale delle trasformazioni da fonti diverse possono essere gestiti da famiglie distinte. Le reliquie del negozio e le verifiche sugli altri sacchetti di reliquie possono invece rientrare insieme nella famiglia delle reliquie.

## Dove intervenire per ottimizzare

Le famiglie offrono anche un modo semplice e preciso di organizzare le ottimizzazioni. Possiamo esaminare il lavoro richiesto da una singola famiglia e pianificare e realizzare i miglioramenti al suo interno.

Quali presupposti possiamo preparare in anticipo? Quali calcoli casuali possiamo evitare di ripetere? Quali candidati possiamo scartare prima? Come conviene eseguire lo stesso lavoro su CPU o GPU? Per ciascuna domanda sappiamo dove guardare.

Così è più facile vedere quali calcoli abbiamo risparmiato in una famiglia e quanto è diventata più veloce. I miglioramenti servono anche ad altre combinazioni di filtri che condividono gli stessi calcoli. Quando una famiglia diventa più conveniente, possiamo tenerne conto nell’ordine di esecuzione e avvantaggiarcene nelle ricerche successive.

Possiamo quindi continuare a ottimizzare nel tempo lavorando su unità ben definite. Anche per una condizione complessa possiamo tornare alla famiglia corrispondente, capire cosa richiede davvero il calcolo e dove valga ancora la pena di migliorarlo.

## Condividere prima i requisiti noti e mantenere indipendenti i calcoli per seme

Naturalmente i risultati delle famiglie possono influenzarsi. Ottenere la Ruota della Preghiera all’inizio modifica le ricompense degli scontri successivi. Anche la reliquia contenuta in una capsula può influire sui calcoli che seguono.

Se hai chiesto esplicitamente di prendere la Ruota della Preghiera alla partenza, lo sappiamo già prima di avviare la ricerca. La famiglia delle ricompense di combattimento può preparare i calcoli supponendo che tu abbia la Ruota, mentre la famiglia di Neow verifica che il seme soddisfi davvero la richiesta iniziale. Ognuna deve comunque far avanzare correttamente i flussi casuali che usa.

In questo modo si può tener conto dell’intera richiesta quando si preparano i dati, mantenendo il più possibile indipendenti i calcoli sui singoli semi. Ogni famiglia ricostruisce lo stato che le serve dallo stesso seme e dai presupposti preparati. Di norma, fra una famiglia e l’altra si passano soprattutto gli identificativi dei semi rimasti.

Questo lascia anche libertà nell’ordine di esecuzione. Se per calcolare le ricompense di combattimento sappiamo già che «bisogna ottenere la Ruota della Preghiera», non occorre aspettare che la famiglia di Neow finisca di elaborare ogni seme solo per apprendere questa informazione. Alla fine occorre comunque che lo stesso seme e una stessa serie di scelte compatibili soddisfino l’intera richiesta.

## Fino a che punto bisogna calcolare il contenuto della capsula?

Potresti anche chiedere solo di prendere una capsula all’inizio, senza avere in mente una reliquia precisa. Se vuoi cercare anche le ricompense degli scontri, bisogna vedere cosa contiene davvero la capsula in quel seme. Nella ricerca in singolo, anche se non hai indicato la Ruota della Preghiera fra le condizioni, ottenerla cambia il numero di gruppi di ricompense. Quali informazioni sulla raccolta servano in seguito dipende da cosa chiedono le condizioni successive. Vedi [[combat-rarity-relics|carte rare e reliquie delle ricompense]].

È anche per questo che una famiglia può riprodurre azioni precedenti. Una raccolta precisa può collegare fra loro diversi calcoli. A volte basta sapere di quanti passi è avanzato il flusso casuale. Altre volte bisogna generare tutte le proposte per sapere da quale risultato proseguire. Le condizioni che hai già espresso si possono usare in anticipo per preparare questi calcoli.

## Cosa verificare prima? Contano il costo e quanti candidati si scartano

Grazie alle famiglie, un seme può passare attraverso i filtri uno alla volta. I candidati sicuramente incompatibili escono il prima possibile e le famiglie successive elaborano solo quelli rimasti.

Anche un filtro molto selettivo può non convenire per primo. Supponiamo che A richieda 1 unità di calcolo per seme e ne scarti nove su dieci, mentre B richieda 10 unità e ne scarti novantanove su cento. Nel caso semplice in cui siano indipendenti e il costo per verifica sia quasi costante, si risparmia lasciando che A, più economico, elimini prima la maggior parte dei candidati e che B elabori la piccola parte rimasta.

Possiamo esprimere il rapporto così.

```text
c = costo di calcolo per un elemento in ingresso a una fase
s = frazione dei candidati rimasti
1-s = frazione dei candidati scartati

Costo per candidato scartato = c / (1-s)
```

Più basso è il valore, meno lavoro prevediamo per scartare un candidato e più conviene anticipare la verifica. Il pianificatore (Planner) può usare queste informazioni per definire progressivamente l’ordine. Le condizioni complesse e l’ottimizzazione dei singoli calcoli rimangono per lo più all’interno delle famiglie.

Nell’esecuzione reale contano anche le condizioni già superate, la differenza fra un insieme completo di dati e pochi candidati sparsi e i limiti delle combinazioni già implementate. Questo semplice modello serve a ottenere un ordine ragionevole e adeguato. Non garantisce l’ordine migliore in assoluto per qualsiasi insieme di condizioni correlate e su ogni dispositivo.

## Stime e verifiche al servizio della ricerca

Stimare il costo delle famiglie deve prima di tutto aiutare la ricerca, dando il giusto posto ai calcoli convenienti e sfruttando subito le nuove ottimizzazioni. Vanno bene anche stime approssimative se motivate. La semplice mancanza di una stima non dovrebbe impedire una ricerca altrimenti eseguibile.

La probabilità delle condizioni, la frazione di candidati che supera una famiglia e il tempo rimanente stimato (ETA) hanno usi distinti. La rarità della richiesta completa può essere molto diversa dalla capacità di una singola famiglia di scartare in anticipo i candidati. Per stimare l’attesa bisogna anche considerare il piano di esecuzione scelto. L’ETA si può ancora migliorare, ma serve anzitutto a dare un’indicazione. Per renderlo più preciso sarebbe eccessivo pretendere di stimare in anticipo i costi di ogni combinazione di condizioni e opzioni.

I semi che superano i filtri rapidi delle famiglie devono ancora essere valutati rispetto all’intera richiesta e ai presupposti dichiarati. Solo i risultati di cui si può confermare la corrispondenza vengono contrassegnati come confermati. I candidati non verificati conservano il loro stato. Se attivi di tua iniziativa il [[map-generation|filtro rapido della mappa con possibili omissioni]], alcuni semi possono sfuggire nelle fasi intermedie. Quelli rimasti vengono verificati come sempre sulla mappa completa.

Le famiglie ci danno unità su cui lavorare nel tempo, sia per i calcoli sia per le ottimizzazioni, e ci permettono di descrivere con precisione questi compromessi. Con l’aumentare delle meccaniche e delle richieste di chi gioca, continuerò a completare e migliorare queste unità per tradurre sempre più richieste in filtri davvero comodi da usare.
