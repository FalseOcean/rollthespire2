# Boss e varianti degli atti

> Meccaniche di riferimento — Slay the Spire 2 Beta 0.115.0

RT2 ti permette di cercare la variante del primo atto, i boss di ciascun atto e la coppia di boss nell’ordine desiderato nell’ultimo atto ad A10. Il gioco genera tutto a inizio partita. Puoi quindi saperlo ben prima di arrivare alla stanza del boss.

## Varianti e registro delle scoperte

| Atto | Variante |
| --- | --- |
| Primo atto | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| Secondo atto | {{act:HIVE}} |
| Terzo atto | {{act:GLORY}} |

Nella versione 0.115.0 solo il primo atto ha varianti casuali. Ogni variante ha nemici, eventi, boss e altri elementi del mondo propri.

Il gioco parte dalle varianti del primo atto già sbloccate. Se hai sbloccato tutto e le hai già scoperte entrambe, {{act:OVERGROWTH}} e {{act:UNDERDOCKS}} hanno ciascuna probabilità 1/2.

In singolo ha la precedenza un atto diverso da quello predefinito che hai sbloccato ma non ancora scoperto. Appena sblocchi {{act:UNDERDOCKS}}, quindi, il gioco potrebbe sceglierlo direttamente. Registrata la scoperta, torna all’estrazione normale. Se le impostazioni iniziali specificano già il primo atto, il gioco usa quello.

## I boss di ciascuna variante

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

Di norma il gioco sceglie un boss fra i tre dell’atto, ciascuno con probabilità 1/3. {{encounter:WATERFALL_GIANT_BOSS}} appartiene a {{act:UNDERDOCKS}} e non può comparire in {{act:OVERGROWTH}}.

L’estrazione del boss condivide con gli eventi, gli incontri normali, le élite e altri contenuti lo stesso generatore del mondo, il cui stato continua ad avanzare. Se cambia la variante, cambiano i candidati e anche le fasi di generazione precedenti. RT2 determina prima la variante effettiva, poi ricostruisce l’identità del boss seguendo la generazione del mondo di quella variante.

## I due boss ad A10

Nell’ultimo atto ad A10 il gioco sceglie normalmente il primo boss e poi estrae il secondo fra i due rimasti. I boss saranno diversi.

Per esempio, in {{act:GLORY}} la probabilità di base della sequenza {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} è **1/3 × 1/2 = 1/6**. L’ordine conta. RT2 permette di specificare separatamente il primo e il secondo boss e di combinare le condizioni sui boss con quelle sulla variante dell’atto.

## A quale scontro arriva il primo nemico forte?

Nell’analisi del seme puoi vedere separatamente l’ordine degli scontri normali e quello delle élite. La sequenza normale inizia con alcuni nemici deboli. In {{act:UNDERDOCKS}} il primo nemico forte occupa il quarto posto, in {{act:HIVE}} già il terzo. Anche uno scontro normale trovato in un punto interrogativo fa avanzare la sequenza di un posto. Se continui a evitare i nemici, potresti finire l’atto senza mai incontrare gli ultimi gruppi.
