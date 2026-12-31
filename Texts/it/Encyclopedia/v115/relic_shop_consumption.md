# Come consumano le sequenze di reliquie i negozi?

Un negozio normale ha inizialmente tre posti per le reliquie. Per i primi due usa Shops per estrarre la rarità comune, non comune o rara. Il terzo è sempre riservato a una reliquia esclusiva del negozio. Per tutti e tre i posti prende le reliquie dalla **coda** del sacchetto corrispondente del giocatore.

## Due estremità dello stesso sacchetto

RT2 mostra per impostazione predefinita le sequenze comuni, non comuni e rare a partire dalla testa. Se per esempio l’ordine è A → B → C → D → E, una ricompensa che pesca dalla testa incontra prima A, mentre il negozio, se estrae questa rarità, inizia a cercare da E. Entrambi attingono allo stesso sacchetto personale da estremità opposte. I forzieri usano un sacchetto condiviso separato, ma una reliquia presa prima da un forziere viene rimossa anche dal tuo sacchetto personale. Viceversa, una reliquia esposta prima sugli scaffali viene rimossa anche dal sacchetto condiviso.

Il negozio salta le reliquie che non può vendere. {{relic:LUCKY_FYSH}}, {{relic:AMETHYST_AUBERGINE}}, {{relic:BOWLER_HAT}}, {{relic:OLD_COIN}} e {{relic:THE_COURIER}} non finiranno sugli scaffali neppure se si trovano in coda al sacchetto. Le prime quattro riguardano i guadagni in oro, mentre Il Corriere influisce sugli sconti e sul rifornimento.

La sequenza delle reliquie esclusive del negozio di RT2 è già ordinata nel verso in cui il negozio le prende ed esclude quelle non vendibili. La prima della lista è la prima reliquia esclusiva che un negozio normale può prelevare.

## Entrare e comprare sono due passaggi distinti

Quando vedi una reliquia sullo scaffale, è già uscita dal sacchetto. Anche se esci subito, quella reliquia non sarà più disponibile per la prossima ricompensa che attinge allo stesso sacchetto. Per i primi due posti si estrae a caso la rarità, mentre la reliquia segue l’ordine del sacchetto. Solo quando la compri entri in possesso della reliquia e in quel momento scattano gli effetti della raccolta.

Se hai {{relic:THE_COURIER}}, dopo aver comprato una reliquia ne arriva un’altra. Anche il rifornimento usa Shops per estrarre comune, non comune o rara, poi prende dalla coda del sacchetto corrispondente. Persino se compri la reliquia esclusiva del terzo posto, il rimpiazzo viene estratto fra queste tre rarità. Per gli effetti del rifornimento sulla merce successiva vedi [[shop-stability]].
