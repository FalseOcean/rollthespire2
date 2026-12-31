# ¿Por qué podemos predecir el futuro?

Si no compraste nada al falso comerciante, ¿por qué puede cambiar la mercancía de la siguiente tienda? El falso comerciante usa la secuencia aleatoria del evento para elegir los artículos, pero calcula los precios con `Shops`. Para cuando ves los precios, la secuencia que usará la siguiente tienda normal ya ha avanzado.

La semilla determina el punto de partida de muchas de las secuencias aleatorias de la Torre. Para calcular un resultado hay que saber de qué secuencia toma números, cuánto ha avanzado esa secuencia y entre qué candidatos se elige. Buscar semillas consiste en ir probando una tras otra, calcular la parte del proceso que te interesa y ver si da el resultado que quieres. Para saber cómo se convierte el texto de la semilla en un punto de partida, sigue con [[seed-history|Semillas. ¿Qué estamos buscando realmente?]].

En una tienda normal, tanto generar cartas como sortear la rareza de las reliquias normales hace avanzar la secuencia de tiendas. Las recompensas de combate se generan con `Rewards`. Cuando ves la recompensa, ya se han usado los números aleatorios. Aunque la omitas, la siguiente se calculará desde el punto al que haya llegado esa secuencia.

Si transformas una carta con Hoja nueva y más adelante abres Caja de Pandora, la caja continuará usando tu secuencia personal `Transformations`. En Arboleda mórfica se usa la secuencia del propio evento. Aunque dos cajas partan de la misma posición aleatoria, la cantidad de cartas que puedan transformar dependerá de cuántos Golpes y cartas de Defensa básicos queden en el mazo y se puedan eliminar.

## ¿Cuántos números aleatorios se usan al barajar?

Efectos como Pintura de guerra, que barajan la lista de candidatas, toman un número de la secuencia original y lo usan para iniciar una secuencia temporal. Esta última se encarga de barajar toda la lista. Añadir una candidata puede cambiar el resultado, pero la secuencia original sigue avanzando un solo paso. Para sortear la maldición final, los Dados de Neow continúan leyendo la misma secuencia personal que usó Pintura de guerra. Para saber cómo rellenar las condiciones de las cápsulas al buscar maldiciones, consulta [[neow-bones-curse|la maldición final de los Dados de Neow]].

Al mirar más lejos, para algunas preguntas también hace falta saber qué ruta seguirás, cuántos combates librarás y qué elegirás en los eventos. Una vez que podemos calcular un resultado según esas decisiones, queda por ver si el buscador permite expresar directamente la condición que quieres. Consulta los ejemplos de [[events|eventos]] y [[event-transform-results|transformaciones de eventos]].
