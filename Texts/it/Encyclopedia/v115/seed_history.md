# Seme, che cosa stiamo cercando davvero?

Quando parliamo di «un seme», di solito quello che vediamo è una sequenza di caratteri simile a questa.

> [[seed:001W48N6QUWB]]

Una semplice stringa.

Viene spontaneo pensare una cosa.

> Se la stringa è diversa, la partita è diversa.
> Basta provare qualche altra stringa per ottenere sempre più risultati.

Ma se ti metti davvero a sviluppare un programma per cercare semi, scopri che le cose sono un po’ più strane di così.

## Quanto è grande un seme?

STS2 genera di norma semi di **12 caratteri**. I semi naturali di RT2 seguono le stesse regole.

Per ogni posizione ci sono **34 caratteri standard** fra cui scegliere. Quando ricopi un seme è facile confondere, per esempio,

> `O` e `0`, `I` e `1`.

Per evitarlo, il gioco converte il testo inserito in maiuscolo, sostituisce le `O` con `0` e le `I` con `1` ed elimina gli spazi all’inizio e alla fine.

Attenzione però, **il formato generato normalmente è solo uno dei formati ammessi**. Il campo del gioco per i semi personalizzati accetta anche testi di lunghezza diversa. Non sei obbligato a inserire proprio 12 caratteri.

Contando solo questi 12 caratteri si ottengono

> **34¹² ≈ 2,386 × 10¹⁸**

ovvero, all’incirca,

> **2,38 miliardi di miliardi di stringhe.**

È già un numero enorme. Questo è il numero di combinazioni del formato. Durante la generazione automatica il gioco filtra anche le parole inappropriate.

Il gioco, però, non usa direttamente quei 12 caratteri per produrre ogni risultato casuale.

C’è ancora un passaggio.

## Dietro il seme c’è un hash

Il gioco converte il testo normalizzato del seme in un valore numerico interno tramite una funzione di hash.

Per i semi normali usa xxHash64 e ottiene un valore radice interno a **64 bit**.

Lo spazio dei valori radice interni ha quindi

> **2⁶⁴ ≈ 1,845 × 10¹⁹**

valori possibili.

Qui c’è un rapporto molto interessante.

> **Lo spazio dei valori radice a 64 bit è addirittura più grande dello spazio delle stringhe standard di 12 caratteri.**

`34¹²` è solo il **12,94%** circa di `2⁶⁴`. Anche se ogni stringa standard corrispondesse a una radice diversa, questa sarebbe la copertura massima. Se ci sono collisioni fra hash, la copertura effettiva è ancora minore.

Quindi non per ogni possibile radice a 64 bit esiste un seme standard di 12 caratteri che le corrisponda.

Detto altrimenti,

> **dentro il gioco c’è un «universo di punti di partenza della casualità» più grande dello spazio dei semi standard scritti come testo. Con questo formato possiamo raggiungerne solo una parte.**

Da qui non segue che anche l’insieme di tutti i testi accettati dal campo personalizzato del gioco possa raggiungere solo quel 12,94%. Ma dalle dimensioni dei due spazi sappiamo per certo che moltissime radici non hanno un seme standard di 12 caratteri corrispondente.

RT2 può calcolare il valore radice dal testo del seme, oppure cercare prima un valore radice adatto alle condizioni e poi il testo da inserire nel gioco.

Supponiamo che io voglia ottenere Incendio da Foglia Nuova di Neow. Posso provare ogni seme o partire dalle partite in cui la prima trasformazione dà Incendio e controllare poi se Neow offre Foglia Nuova e se le altre condizioni sono soddisfatte.

Per i semi naturali serve comunque una stringa di 12 caratteri che il gioco possa generare casualmente. In modalità Pro l’[[searching|intervallo esteso]] ammette stringhe più lunghe, rendendo accessibili altre partite.

Testi diversi possono comunque dare lo stesso hash. Con la stessa versione, la stessa configurazione e le stesse azioni rilevanti, potrebbero quindi produrre gli stessi risultati a partire dallo stesso stato casuale iniziale. Per il rapporto fra stato casuale e azioni puoi continuare con [[why-predictable]].

## Cosa fa davvero il programma di ricerca?

Mi piace molto immaginare l’intero spazio dei testi dei semi come un cielo stellato.

Ogni seme che puoi inserire è una stella. Alcune stelle hanno nomi diversi, ma potrebbero portare allo stesso punto di partenza.

Quasi sempre la domanda che ci interessa non è

> «Che cosa c’è su questo pianeta, in ogni minimo dettaglio?»

Abbiamo semplicemente una richiesta.

> «Aiutami a trovare in questo cielo le stelle con una certa caratteristica.»

È proprio quello che fa il **filtro di ricerca**.

Per esempio,

> alla partenza devo ottenere una determinata reliquia di Neow.
> Fra le reliquie di {{relic:NEOWS_BONES}} devono comparire due reliquie precise.
> La trasformazione di {{relic:LEAFY_POULTICE}} deve dare una carta specifica.
> Nel primo atto devo incontrare un certo boss.

Il filtro prende un seme dopo l’altro, ricostruisce la parte dello stato casuale che serve davvero per quella condizione e si chiede

> **La soddisfa?**

Se è certo che la risposta sia no, passa subito al seme successivo. Se non può ancora stabilirlo, lo lascia alle verifiche successive.

Ecco perché alcune condizioni che sembrano molto complesse in realtà si possono filtrare molto velocemente.

Prendiamo per esempio

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → una trasformazione specifica

Per chi gioca è già una bella catena di condizioni.

Ma avvengono tutte molto presto e la storia delle estrazioni casuali da ricostruire è brevissima. Per le opzioni precise e i presupposti delle trasformazioni puoi consultare [[neow-offer]] e [[neow-transform]].

Il computer, in pratica, non ha quasi fatto in tempo ad «atterrare» su questa stella che sa già se è quella che cerchiamo.

## Lo strumento di previsione fa un altro lavoro

Il punto di partenza di una previsione è

> **un seme già scelto.**

A questo punto smettiamo di chiederci

> «Soddisfa i requisiti?»

e cominciamo a chiederci

> «Cosa c’è davvero in questo seme?»

Se con il filtro cerchiamo le stelle nel cielo, fare una previsione è più come

> **atterrare davvero su quella stella e cominciare a esplorarla.**

Appena atterrati, tante cose sono facili da vedere.

Per esempio,

> cosa propone Neow,
> chi è il boss,
> in che ordine sono le reliquie nei sacchetti iniziali,
> com’è fatta la mappa.

Queste informazioni sono già in gran parte determinate all’inizio della partita. Per prevederle basta andare poco in profondità.

Ma se poi chiediamo

> **Quali carte dorate riceverò come ricompensa dopo aver battuto il boss del primo atto?**

le cose cambiano completamente.

Per conoscere questa ricompensa, infatti, non basta sapere

> seme + boss.

Ci serve qualcos’altro.

Prima di arrivare al boss, chi gioca potrebbe aver già ricevuto molte ricompense di combattimento e ciascuna fa avanzare lo stato casuale di Rewards. La normale ricompensa di carte dorate del boss usa una probabilità fissa per le carte rare. Non si può applicare direttamente il modificatore di rarità accumulato con le ricompense normali. Quale carta dorata uscirà di preciso, però, dipende ancora dai numeri casuali consumati in precedenza.

Che strada hai preso, quanti scontri hai affrontato, se nel mezzo hai attivato ricompense extra, se hai ottenuto reliquie che cambiano le ricompense…

Tutto questo può influire sulle carte che vedrai alla fine, dopo il boss. Per le ipotesi sulle ricompense vedi [[combat]].

Quindi, per risponderti, lo strumento di previsione non può semplicemente «saltare alla fine del primo atto per dare un’occhiata».

Deve sapere

> **come sei arrivato fin qui.**

### Più si va in profondità, più costa la «storia»

La difficoltà di una previsione, quindi, non dipende soltanto da

> quanto è lontano dall’inizio il risultato.

Conta ancora di più

> **quanta parte dello stato precedente occorre determinare per ottenere quel risultato.**

Un risultato che arriva molto tardi ma usa un generatore casuale indipendente può essere facilissimo da prevedere.

Al contrario, anche per una ricompensa del primo atto può essere difficile dare subito una risposta, se dipende dallo stato accumulato lungo tutta la strada.

Oggi puoi vedere prima le parti note nell’[[analysis|analisi del seme]]. Una volta iniziata una partita in singolo, puoi partire dalla situazione attuale e calcolare i guadagni dell’atto seguendo il [[path-prediction|percorso che hai disegnato]] e le tue scelte. Per le decisioni che non hai ancora preso bisognerà comunque aspettare che sia tu a scegliere.

## Il filtro trova per forza tutti i risultati?

Voglio aiutarti a trovare il prima possibile un seme che tu abbia davvero voglia di giocare. Ogni ricerca parte da un intervallo. Usa le condizioni meno costose per scartare i candidati palesemente incompatibili e poi verifica i semi rimasti. «Confermato» indica che il risultato ha superato la verifica finale del modello per questa ricerca. Se mancano informazioni per completarla o hai scelto di saltarla, il risultato sarà «Non verificato».

Ecco un esempio concreto di scelta da fare. Se cerchi un seme in base alla mappa, puoi attivare il «Filtro rapido della mappa con possibili omissioni». Fa una prima selezione su una mappa intermedia e può eliminare in anticipo alcuni semi che alla fine soddisferebbero i requisiti. Se vuoi conservare queste possibilità, lascialo disattivato e lascia che la ricerca valuti la mappa completa. Vedi [[map-generation|generazione della mappa]].

Se metti insieme diverse condizioni molto rare e una ricerca non trova risultati, controlla prima quanto è grande l’intervallo esaminato e quali presupposti richiede l’obiettivo. Dimostrare che in tutto il cielo non esiste neanche una stella adatta sarebbe un altro lavoro. Vedi [[reading-guide]] e [[faq]].

## Perché ho smesso di adattare RT2 alla 0.107?

Ci sono ragioni sia tecniche sia legate alle dimensioni dello spazio dei semi.

Nelle versioni che ho verificato, la 0.107.1 e la 0.108.0, alla fine il gioco usava per il seme una **radice a 32 bit**.

Il limite teorico era di appena

> **2³² ≈ 4,29 miliardi**

Dalla 0.109.0 in poi i semi normali usano un hash a 64 bit.

Siamo passati da

> 4,29 miliardi

a uno spazio dei valori radice interni enormemente più grande.

Per giocare normalmente, 4,29 miliardi sono già tantissimi.

Ma per uno strumento di ricerca come RT2, in cui si continuano ad aggiungere condizioni su condizioni, quello spazio comincia presto a stare stretto.

Supponiamo che in media una certa condizione si verifichi

> una volta ogni dieci milioni di punti di partenza diversi.

Se continui a sommare altri requisiti rari, potrebbero rimanere pochissime occasioni. Le condizioni non sono necessariamente indipendenti, quindi non puoi semplicemente moltiplicare le probabilità. Ma nel vecchio spazio, con un massimo di circa 4,29 miliardi di radici, l’idea che

> **non ci sia nemmeno un risultato nell’intero spazio**

è tutt’altro che inverosimile. Nemmeno un testo del seme più lungo permette di superare quel limite. Le nuove versioni ci danno più possibilità da esplorare, pur senza garantire che ogni combinazione abbia una soluzione.

Intanto, fra le funzioni di RT2 di cui devo occuparmi oggi ci sono già

> la ricerca su GPU,
> previsioni più complesse per Neow e le reliquie,
> il multigiocatore,
> le mappe,
> la compatibilità con gli ambienti con mod,
> sempre più combinazioni di condizioni che coinvolgono meccaniche diverse.

Riportare tutto questo alla 0.107 con compatibilità completa sarebbe difficile. Cambiare l’algoritmo di hash sarebbe solo una parte del lavoro.

Dovrei ricontrollare le interfacce del vecchio gioco, le riserve, il consumo di numeri casuali e le meccaniche, adattare il programma e continuare a mantenere quegli adattamenti nel tempo.

Per uno spazio dei semi sensibilmente più piccolo, dove combinando condizioni estreme potrebbe persino mancare una soluzione, sostenere tutti questi costi di compatibilità e manutenzione

> **secondo me ormai rende poco.**

Per questo oggi RT2 concentra i suoi sforzi sulle versioni successive.

Anche i semi della 0.107 hanno il loro valore.

È solo che per uno strumento il cui obiettivo è sempre più

> **«aiutare chi gioca a trovare semi estremi e molto specifici»**

lo spazio più ampio dei semi delle nuove versioni è di per sé una parte importantissima del lavoro.
