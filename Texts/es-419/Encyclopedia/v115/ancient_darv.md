# En qué acto aparece Darv y qué reliquias ofrece

En la versión 0.115.0 del juego base, Darv es el único Ancestral que comparten el segundo y el tercer acto. **Que se asigne a un acto solo lo convierte en candidato. Puede que no te lo encuentres.** Estas probabilidades corresponden al juego base con todo desbloqueado. Consulta [[default-environment]].

## Tras la asignación se sortea el Ancestral

Al generar el mundo, el juego trata primero el segundo acto y luego el tercero. Primero decide si asigna a Darv al segundo. Si no lo hace, decide si lo asigna al tercero. En cuanto lo asigna, lo retira de la lista compartida y ya no puede entrar en ningún acto posterior.

| Resultado | Probabilidad de asignación | Probabilidad final de encuentro |
| --- | --- | --- |
| Segundo acto | 1/2 | Aprox. 1/8 |
| Tercer acto | 1/4 | Aprox. 1/16 |
| Ninguno de los dos | 1/4 | — |

Por ejemplo, si va al segundo acto, Darv se suma a Orobas, Pael y Tezcatara. De esos cuatro candidatos se elige al Ancestral que verás en ese acto.

## Reliquias de cada acto

Los dos actos comparten siete candidatas fijas.

- {{relic:ASTROLABE}}
- {{relic:BLACK_STAR}}
- {{relic:CALLING_BELL}}
- {{relic:EMPTY_CAGE}}
- {{relic:PANDORAS_BOX}}
- {{relic:RUNIC_PYRAMID}}
- {{relic:SNECKO_EYE}}

{{relic:PANDORAS_BOX}} queda fuera si un modificador de la partida vacía el mazo del jugador.

En el segundo acto se añaden {{relic:ECTOPLASM}}, {{relic:SOZU}}, {{relic:PHILOSOPHERS_STONE}} y {{relic:VELVET_CHOKER}}. Suele haber **11 candidatas normales**. En el tercero desaparecen {{relic:ECTOPLASM}} y {{relic:SOZU}}, pero se mantienen {{relic:PHILOSOPHERS_STONE}} y {{relic:VELVET_CHOKER}}. Suelen quedar **9**.

## Cómo se barajan las reliquias y cuándo entra {{relic:DUSTY_TOME}}

El juego elige una reliquia de cada grupo y baraja las elegidas. En el juego base solo hay una por grupo, pero el sorteo se realiza igualmente y hace avanzar el generador aleatorio del evento de Darv. La predicción debe reproducir también esos sorteos.

Después hay dos posibilidades igual de probables. El juego puede **conservar las tres primeras** o **conservar las dos primeras y poner {{relic:DUSTY_TOME}} en la tercera posición**. Como {{relic:DUSTY_TOME}} queda fuera de la mezcla normal, su probabilidad es directamente **1/2**. Puede aparecer junto a dos reliquias normales concretas, pero ya no cabe una tercera.

Si hay n candidatas normales válidas, la probabilidad de que aparezca una en concreto es la media de las dos posibilidades, **(3/n + 2/n) ÷ 2 = 5/(2n)**. Con los ajustes predeterminados ronda el **22,7 %** en el segundo acto y el **27,8 %** en el tercero. Si se excluyen candidatas como {{relic:PANDORAS_BOX}}, hay que volver a calcularla.

## Qué puede comprobar RT2

Puedes pedir que Darv aparezca en un acto concreto, que ofrezca una reliquia o que ofrezca varias juntas. Cuando aparece {{relic:DUSTY_TOME}}, el juego prepara su contenido con el generador de recompensas del jugador actual (Rewards RNG) y las cartas de Ancestral disponibles. **Pedir que te lo ofrezca deja sin especificar las cartas que contiene**. Consulta [[why-predictable]] para entender el azar y [[ancient]] para distinguir identidad, requisitos y opciones.

Si eliges {{relic:ASTROLABE}} o {{relic:PANDORAS_BOX}}, también puedes indicar el resultado de la transformación. En [[transform|combinaciones de transformaciones]] verás cómo influyen las cartas elegidas, la cantidad y las transformaciones anteriores.
