# Cartas raras y reliquias que cambian las recompensas de combate

¿Por qué cuesta tanto ver cartas raras en los primeros combates normales? ¿Y por qué cambian las recompensas siguientes al conseguir Rueda de plegaria? Cada vez que el juego genera una carta de recompensa normal, tiene en cuenta su rareza para calcular la probabilidad de la siguiente.

## Ajuste de rareza

| Parámetro | A0–A6 | A7+ |
| --- | --- | --- |
| Probabilidad base de carta rara en combate normal | 3 % | 1,49 % |
| Aumento por cada carta que no sea rara | +1 punto porcentual | +0,5 puntos porcentuales |
| Ajuste inicial y tras salir una rara | -5 % | -5 % |
| Ajuste máximo | +40 % | +40 % |

Para cada carta de recompensa normal se sortea primero la rareza y después la carta. La probabilidad de que sea rara es la base más el ajuste actual. En A0, justo después de reiniciarse el ajuste, sumar el 3 % y el -5 % da menos de cero. Ninguna de las tres cartas de un grupo normal puede ser rara. Cada carta que se genera sin ser rara sube el ajuste 1 punto porcentual. Tras las tres, la siguiente tiene un 1 % de posibilidades. Si la primera carta de un grupo es rara, las otras dos ya se calculan con el ajuste reiniciado, incluso si decides no llevarte ninguna.

Los jefes tienen reglas propias. Los que dan cartas como recompensa de combate ofrecen directamente cartas raras y también reinician el ajuste al -5 %.

## {{relic-icon:PRAYER_WHEEL}} y Caramelos duros

{{relic:PRAYER_WHEEL}} añade un grupo completo de tres cartas tras cada combate contra enemigos normales. Este grupo adicional sigue las reglas del combate normal, continúa usando Rewards y sigue leyendo y actualizando el ajuste de rareza.

Cuando se activa {{relic-icon:LASTING_CANDY}}, añade una carta de poder a la recompensa y las tres cartas pasan a ser cuatro. En un combate normal, esta carta usa directamente la probabilidad base de rareza. En A0–A6 es del 3 % y en A7+ del 1,49 %. Así, aunque ninguna de las tres cartas normales pueda ser rara todavía, la de poder sí tiene posibilidades. Usa Rewards, pero salga la rareza que salga deja intacto el ajuste normal.

{{relic:WING_CHARM}} elige una de las cartas de recompensa que admitan el encantamiento Velocidad y se lo aplica. Siempre que haya una carta válida, esta elección usará tu propia secuencia Rewards. Las recompensas siguientes continuarán desde esa nueva posición.

## {{relic-icon:WHITE_BEAST_STATUE}} y la probabilidad de conseguir pociones

En combates normales, la probabilidad de recibir una poción empieza en el 40 %. Si no sale en el primero, la próxima vez será del 50 %. Si sale, bajará al 30 %. En cada tirada posterior subirá si no sale y bajará si sale, siempre en 10 puntos porcentuales.

{{relic:WHITE_BEAST_STATUE}} da directamente una poción, se salta la tirada que decide si la recibes y deja la probabilidad como estaba. Aún hay que sortear la rareza y la poción concreta.

## ¿Qué efectos tiene en cuenta RT2 al buscar?

Primero hay que ver qué conseguiste de verdad al empezar con Neow. Puede que {{relic-icon:SMALL_CAPSULE}} te diera {{relic:PRAYER_WHEEL}}, que con {{relic-icon:NEOWS_BONES}} consiguieras {{relic-icon:LARGE_CAPSULE}} y te saliera {{relic:LASTING_CANDY}}, o que en una cápsula te tocara {{relic:WHITE_BEAST_STATUE}}.

La búsqueda incorpora a la secuencia los efectos que el modelo conoce de las reliquias que llevas desde el inicio. Por ejemplo, en solitario, aunque dejes en blanco el contenido de una cápsula, si te toca Rueda de plegaria se cuenta también su grupo de cartas adicional. Si el efecto del inicio sobre las recompensas es incierto, los resultados afectados quedan sin confirmar. Para los efectos que se activan al obtener la reliquia, consulta [[neow-capsule]].

Si solo pediste que Rueda de plegaria figure en la cola de reliquias, lo que buscas es la oportunidad de conseguirla más adelante. Las recompensas de los primeros combates se calculan con las reliquias que de verdad tenías al empezar.

## Condiciones de combate de {{card:THE_HUNT}}

Cuando {{card:THE_HUNT}} mata al enemigo y activa su efecto, también añade un grupo de tres cartas. Las reglas para generarlo son fijas, pero activarlo depende de que robes la carta, la juegues y des el golpe de gracia en combate. El filtro de recompensas de RT2 calcula la secuencia suponiendo que aún no se ha producido esa recompensa extra.
