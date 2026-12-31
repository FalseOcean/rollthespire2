# Jefes y variantes de acto

> Mecánicas de referencia de Slay the Spire 2 Beta 0.115.0

RT2 permite filtrar por variante del primer acto, por jefe de cada acto y por la pareja de jefes en orden del último acto en A10. Todo eso se genera al empezar. Puedes saberlo sin llegar a la sala del jefe.

## Variantes y registro de descubrimientos

| Acto | Variantes |
| --- | --- |
| Primero | {{act:OVERGROWTH}} / {{act:UNDERDOCKS}} |
| Segundo | {{act:HIVE}} |
| Tercero | {{act:GLORY}} |

En la versión 0.115.0 solo el primer acto tiene variantes aleatorias. Cada una tiene sus propios enemigos, eventos, jefes y otros elementos del mundo.

El juego empieza por reunir las variantes desbloqueadas del primer acto. Con todo desbloqueado y ambas variantes descubiertas, {{act:OVERGROWTH}} y {{act:UNDERDOCKS}} tienen una probabilidad de 1/2 cada una.

En solitario, si ya desbloqueaste una variante distinta de la predeterminada pero aún no la has descubierto, tiene prioridad. Por eso, nada más desbloquear {{act:UNDERDOCKS}}, el juego puede elegirla directamente. Una vez registrada como descubierta, se recupera el sorteo normal. Si especificaste el primer acto en la configuración inicial, se usa esa elección.

## Jefes de cada variante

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

En circunstancias normales se elige uno de los tres jefes de cada lista, con una probabilidad de 1/3 cada uno. {{encounter:WATERFALL_GIANT_BOSS}} pertenece a {{act:UNDERDOCKS}}, así que no puede combinarse con {{act:OVERGROWTH}}.

El sorteo de jefes comparte con los eventos, los encuentros normales y los enemigos élite, entre otros, un generador aleatorio del mundo que sigue avanzando. Al cambiar la variante cambian tanto los posibles jefes como los pasos previos de la generación del mundo. RT2 determina primero la variante y reconstruye el sorteo del jefe siguiendo la generación de esa variante.

## Los dos jefes de A10

En el último acto de A10 se elige el primer jefe como siempre. El segundo se sortea entre los dos restantes, así que no se repiten.

Por ejemplo, en {{act:GLORY}} la probabilidad de base de encontrar {{encounter:QUEEN_BOSS}} → {{encounter:AEONGLASS_BOSS}} es **1/3 × 1/2 = 1/6**. El orden importa. En RT2 puedes indicar por separado el primer jefe y el segundo, o combinar los filtros de jefe y variante.

## ¿En qué combate llega el primer enemigo fuerte?

El análisis de semillas muestra por separado el orden de los combates normales y el de los enemigos élite. Los primeros combates normales son contra enemigos débiles. En {{act:UNDERDOCKS}} el primer encuentro fuerte ocupa la cuarta posición de la lista normal, pero en {{act:HIVE}} ocupa la tercera. Una interrogación que resulte ser un combate normal también hace avanzar la lista una posición. Si vas esquivando enemigos, puede que acabes el acto sin ver los últimos grupos.
