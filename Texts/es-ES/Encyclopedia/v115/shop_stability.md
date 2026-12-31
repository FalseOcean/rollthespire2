# ¿Qué resultados de las tiendas pueden cambiar con facilidad?

Shops suele ser más fácil de predecir por número de visitas que Rewards, pero también se usa fuera de la generación del inventario inicial de las tiendas normales. Por eso, cuando digo que las cartas incoloras se pueden predecir de forma estable, doy por hecho que entre esas tiendas nada más ha hecho avanzar Shops.

## Antes de vender nada, el falso comerciante ya ha calculado los precios

El evento usa su propia secuencia aleatoria para elegir seis reliquias falsas de entre las posibles. La bolsa de exclusivas de tienda del jugador queda intacta. Sin embargo, al generar los artículos, la variación del precio de cada uno usa la secuencia Shops del jugador.

Así que, aunque salgas de allí sin comprar nada, la siguiente tienda normal puede leer números aleatorios de otra posición y ofrecer otras cartas incoloras. Generar esos seis artículos es fácil. Lo difícil es saber si te encontrarás con el falso comerciante en la ruta que acabes eligiendo. El filtro de tiendas aún no reconstruye esa historia para cada semilla.

## La reposición de Repartidor sigue haciendo avanzar Shops

Con {{relic-icon:THE_COURIER}} se repone cada artículo que compras. El descuento en sí no necesita números aleatorios, pero hay que generar el nuevo artículo o su precio. Aunque compres algo distinto de una carta incolora, la reposición hará avanzar Shops y puede cambiar las cartas incoloras de las tiendas siguientes.

Hay una diferencia entre reponer una posición de reliquia y sacar otra exclusiva de tienda. Cuando compras la exclusiva, se puede reponer esa posición. La nueva reliquia se sortea entre comunes, poco comunes y raras. **La categoría exclusiva de tienda queda fuera de la nueva tirada**. Por eso, incluso comprando una y otra vez con Repartidor, en la misma tienda no irán apareciendo las siguientes reliquias exclusivas de la cola.

Ni el falso comerciante ni la reposición de Repartidor sacan reliquias de la bolsa de exclusivas de tienda. Bajo esos dos efectos, la exclusiva inicial de cada tienda normal sigue correspondiendo a su número de visita. Para otras mecánicas que retiran reliquias directamente o cambian cuáles se pueden vender, consulta [[relic-shop-consumption]]. Para la bolsa compartida de los cofres, consulta [[relic-chests]].

## De qué supuestos parto al filtrar

Para incluir al falso comerciante y las reposiciones necesitaría saber si de verdad apareció el evento, si conseguiste Repartidor, qué compraste y cuántas veces se repuso la mercancía. Son peticiones razonables, pero de momento el filtro de tiendas no admite esos datos de la ruta.

Así que para consultar las cartas incoloras, **generamos en orden el inventario inicial de las tiendas normales sin consumos adicionales de Shops entre ellas**. En esas condiciones hay una relación estable entre las cartas incoloras y el número de visita. Si al jugar sucede algo de lo descrito antes, habrá que volver a evaluar las tiendas posteriores. Las exclusivas de tienda suelen ser más estables. Por eso las saqué de la secuencia general de reliquias y les di un apartado en la página de tiendas. Para el acceso y la numeración, consulta [[shop]].
