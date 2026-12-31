# ¿Qué se vende en cada tienda?

Puedes filtrar las tiendas por reliquias, cartas incoloras y pociones. Siempre hay una carta incolora infrecuente y una rara. La reliquia exclusiva de tienda sale de su propia bolsa. Las cartas de personaje también usan `Shops`, pero las recompensas de cartas generadas en combates anteriores cambian el ajuste de rareza y eso puede alterar las cartas a la venta. Por eso de momento no he incluido un filtro de cartas de personaje concretas.

## Las tiendas se cuentan al entrar

Se numeran **en el orden en que entras en las tiendas normales**. Si pasas de largo, la tienda no cuenta. Aunque encuentres lo que quieres en la segunda, todavía necesitarás una ruta que te permita entrar en dos tiendas. En multijugador cada jugador tiene su propio inventario de tienda.

- Para las reliquias normales se miran las posiciones izquierda y central de las primeras tiendas (de 1 a 3). Deben aparecer todos los objetivos, pero pueden repartirse entre varias tiendas y da igual la posición.
- Para la exclusiva de tienda de la tercera posición y las dos cartas incoloras puedes indicar por separado el número de tienda o pedir que aparezcan dentro de un intervalo. Cada condición se configura por separado, hasta las cinco primeras tiendas.
- Las pociones se filtran por jugador y número de tienda. Hay tres por tienda.

Puedes consultar el inventario inicial de cinco tiendas. En el análisis de semillas se empieza por la primera y en partida por la siguiente que aún no se haya generado. El subtotal suma los precios antes de los descuentos. El filtro confirma que el artículo estará a la venta. Comprarlo dependerá del oro que lleves al entrar.

Cada tienda continúa desde el estado en que quedó Shops **tras generar el inventario completo** de la anterior. Los precios del falso comerciante y la reposición de Repartidor pueden adelantar esa secuencia unos pasos más. Consulta [[shop-stability]]. Para la extracción de reliquias, consulta [[relic-shop-consumption]].
