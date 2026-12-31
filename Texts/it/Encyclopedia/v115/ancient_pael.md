# Pael, tre gruppi di candidate con pesi diversi

Pael offre una reliquia per ciascuna delle tre posizioni. La prima viene estratta da un gruppo fisso, la seconda dipende dal mazzo e usa pesi diversi, la terza dipende dal fatto che tu abbia già un animaletto ottenuto da un evento. Gruppi e probabilità si riferiscono al gioco base 0.115.0. Per le condizioni vedi [[default-environment]].

## Prima posizione, una scelta fra tre fisse

{{relic:PAELS_FLESH}}, {{relic:PAELS_HORN}} e {{relic:PAELS_TEARS}} partecipano sempre, ciascuna con probabilità **1/3**.

## Seconda posizione, requisiti e pesi

{{relic:PAELS_WING}} e {{relic:PAELS_GROWTH}} partecipano sempre. Le altre due possono comparire alle seguenti condizioni.

- {{relic:PAELS_CLAW}} richiede nel mazzo attuale almeno **3 carte Difendi che possano ricevere l’incantamento Viscidume**. La sola etichetta Difendi non basta, la carta deve anche rispettare le regole dell’incantamento.
- {{relic:PAELS_TOOTH}} richiede nel mazzo attuale almeno **5 carte che si possano rimuovere normalmente**.

{{relic:PAELS_WING}} e, quando disponibili, {{relic:PAELS_CLAW}} e {{relic:PAELS_TOOTH}} hanno ciascuna **peso 2**. {{relic:PAELS_GROWTH}} ha solo **peso 1**. Le quattro reliquie hanno quindi probabilità diverse.

| Disponibilità delle due reliquie con requisiti | {{relic:PAELS_WING}} | {{relic:PAELS_CLAW}} | {{relic:PAELS_TOOTH}} | {{relic:PAELS_GROWTH}} |
| --- | --- | --- | --- | --- |
| Nessuna | 2/3 | 0 | 0 | 1/3 |
| Solo {{relic:PAELS_CLAW}} | 2/5 | 2/5 | 0 | 1/5 |
| Solo {{relic:PAELS_TOOTH}} | 2/5 | 0 | 2/5 | 1/5 |
| Entrambe | 2/7 | 2/7 | 2/7 | 1/7 |

Anche se cerchi solo {{relic:PAELS_WING}}, indica correttamente i requisiti delle altre due. Il loro ingresso nel gruppo fa passare la probabilità di {{relic:PAELS_WING}} da **2/3** a **2/7**.

## Terza posizione, hai un animaletto ottenuto da un evento?

Se non ne hai, {{relic:PAELS_EYE}}, {{relic:PAELS_BLOOD}} e {{relic:PAELS_LEGION}} hanno ciascuna probabilità **1/3**. Se ne hai già uno, {{relic:PAELS_LEGION}} esce dal gruppo e {{relic:PAELS_EYE}} e {{relic:PAELS_BLOOD}} hanno ciascuna probabilità **1/2**.

Nella Proliferazione del primo atto, l’evento {{event:BYRDONIS_NEST}} può darti {{card:BYRDONIS_EGG}}. **Finché è nel mazzo, l’uovo conta già come animaletto di un evento, anche prima della schiusa.** Quando arrivi da Pael, quindi, {{relic:PAELS_LEGION}} è già fuori gioco. Anche {{relic:BYRDPIP}}, che ottieni facendo schiudere l’uovo in un luogo di riposo, conta come animaletto di un evento. Il requisito resta invariato.

## Indica la situazione prevista all’incontro

Gli obiettivi di RT2 sono le reliquie che vuoi vedere fra le proposte. I requisiti per {{relic:PAELS_CLAW}}, {{relic:PAELS_TOOTH}} e {{relic:PAELS_LEGION}} riguardano invece la situazione all’arrivo da Pael. Spuntare «Disponibile» serve a definire la rosa effettiva delle candidate, senza chiedere che quella reliquia venga estratta. Anche se non cerchi {{relic:PAELS_LEGION}}, devi tener conto dell’uovo che possiedi. Per la distinzione tra obiettivi e presupposti vedi [[ancient]], per il principio comune della casualità vedi [[why-predictable]].
