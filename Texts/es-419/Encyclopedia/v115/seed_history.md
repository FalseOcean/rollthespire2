# Semillas. ¿Qué estamos buscando realmente?

Cuando hablamos de una semilla, lo que solemos ver es una cadena de caracteres parecida a esta.

> [[seed:001W48N6QUWB]]

Eso es lo que llamamos una semilla.

Es fácil pensar lo siguiente.

> «Si cambia la cadena, cambia la partida.
> Cuantas más cadenas pruebe, más resultados distintos encontraré».

Pero en cuanto te pones a hacer un buscador de semillas, descubres que la cosa es un poco más extraña.

## ¿Qué tamaño tiene una semilla?

STS2 genera por defecto semillas de **12 caracteres**. Las semillas naturales de RT2 siguen las mismas reglas.

Para cada posición se elige uno de **34 caracteres normalizados**. Al copiar una semilla es fácil confundir, por ejemplo,

> la `O` con el `0` o la `I` con el `1`.

Para evitarlo, el juego pasa el texto a mayúsculas, sustituye la `O` por un `0` y la `I` por un `1`, y elimina los espacios en blanco de los extremos.

Ahora bien, **el formato que se genera por defecto es solo uno de los que puedes introducir**. El campo de semilla personalizada del juego acepta también textos de otras longitudes. No te obliga a escribir exactamente 12 caracteres.

Si contamos solo esos 12 caracteres, tenemos

> **34¹² ≈ 2,386 × 10¹⁸**

o, aproximadamente,

> **2,38 trillones de cadenas distintas.**

Ya es muchísimo. Es el número de combinaciones del formato. Al generar semillas automáticamente, el juego también filtra palabras inapropiadas.

Pero el juego no usa directamente esos 12 caracteres para producir cada resultado aleatorio.

Hay otro paso.

## Después de la semilla viene el hash

El juego convierte el texto normalizado de la semilla en un valor numérico interno mediante una función hash.

Para las semillas normales usa xxHash64 y obtiene un valor raíz interno de **64 bits**.

Así que el espacio de valores raíz internos tiene

> **2⁶⁴ ≈ 1,845 × 10¹⁹**

valores posibles.

Aquí hay una relación que me parece muy curiosa.

> **El espacio de valores raíz de 64 bits es en realidad mayor que el de textos de semillas estándar de 12 caracteres.**

`34¹²` equivale apenas al **12,94 %** de `2⁶⁴`. Incluso si cada cadena estándar diera un valor raíz distinto, ese sería el máximo que podríamos cubrir. Si hay colisiones de hash, la cobertura real será menor.

Así que hay valores raíz de 64 bits a los que no corresponde ninguna semilla estándar de 12 caracteres.

Dicho de otra manera,

> **dentro del juego hay un «universo de puntos de partida del azar» más grande que el espacio de textos de semillas estándar. Con ese formato solo podemos llegar a una parte de él.**

Esto no quiere decir que todos los textos que admite el campo de semilla personalizada del juego estén limitados a ese 12,94 %. Lo que sí sabemos, solo por el tamaño de ambos espacios, es que muchos valores raíz carecen de una semilla estándar de 12 caracteres que les corresponda.

RT2 puede calcular el valor raíz a partir del texto de la semilla. También puede buscar primero un valor raíz que cumpla tus condiciones y luego un texto que puedas ingresar en el juego.

Por ejemplo, quiero que Hoja nueva de Neow me dé Avivallamas. Podría probar todas las semillas o empezar por las partidas cuya primera transformación da Avivallamas y comprobar después si Neow ofrece Hoja nueva y se cumplen las demás condiciones.

Para las semillas naturales hace falta una cadena de 12 caracteres que el juego pueda generar al azar. En modo Pro, las [[searching|semillas ampliadas]] admiten textos más largos que permiten acceder a partidas antes inalcanzables.

Textos distintos aún pueden dar el mismo hash. Con la misma versión, la misma configuración y las mismas acciones relevantes, pueden producir los mismos resultados al compartir el punto de partida del azar. Para saber cómo se relacionan el estado aleatorio y tus acciones, sigue con [[why-predictable]].

## ¿Qué hace exactamente el buscador?

Me gusta imaginar todo el espacio de textos de semillas como un cielo estrellado.

Cada semilla que puedes escribir es una estrella. Algunas estrellas tienen nombres distintos y aun así pueden llevar al mismo punto de partida.

Casi nunca lo que queremos saber es

> «¿Qué hay en cada rincón de este planeta?».

Lo que solemos pedir es algo más concreto.

> «Ayúdame a encontrar en este cielo las estrellas que tienen cierta característica».

Eso hace el **buscador**.

Por ejemplo,

> al empezar tengo que conseguir una reliquia concreta de Neow,
> en {{relic:NEOWS_BONES}} tienen que aparecer dos reliquias concretas,
> con {{relic:LEAFY_POULTICE}} tiene que salir una carta que he elegido,
> el primer acto tiene que tener cierto jefe.

El buscador toma semillas una tras otra, reconstruye solo la parte del estado aleatorio que hace falta para esa condición y pregunta

> **¿La cumple?**

Si puede asegurar que no, pasa inmediatamente a la siguiente. Si aún no puede saberlo, la guarda para las comprobaciones posteriores.

Por eso algunas condiciones que parecen muy complicadas se pueden filtrar a toda velocidad.

Por ejemplo,

> Neow → {{relic:NEOWS_BONES}} → {{relic:LEAFY_POULTICE}} → una transformación concreta

ya es una cadena bastante larga de requisitos para quien juega.

Pero todo ocurre muy pronto y la historia aleatoria que hay que reconstruir es muy corta. Para las opciones concretas y los supuestos de las transformaciones, consulta [[neow-offer]] y [[neow-transform]].

Para la computadora, casi antes de «aterrizar» en la estrella ya está claro si es la que buscábamos.

## El predictor tiene otra tarea

El punto de partida del predictor es

> **una semilla que ya conocemos.**

Dejamos de preguntar

> «¿Cumple los requisitos?»

y empezamos a preguntar

> «¿Qué hay exactamente en esta semilla?».

Si el buscador localiza estrellas en el cielo, predecir se parece más a

> **aterrizar de verdad en una estrella y salir a explorarla.**

Nada más aterrizar hay muchas cosas fáciles de ver.

Por ejemplo,

> qué ofrece Neow,
> quién es el jefe,
> en qué orden están las reliquias en las bolsas iniciales,
> qué aspecto tiene el mapa.

Todo esto queda prácticamente fijado al empezar. Para predecirlo basta con mirar un poco por encima.

Pero si seguimos preguntando

> **¿Qué cartas doradas me ofrecerán al derrotar al jefe del primer acto?**

la cosa cambia por completo.

Para averiguar esa recompensa no basta con saber

> semilla + jefe.

Hace falta algo más.

Antes de llegar al jefe quizá hayas recibido muchas recompensas de combate. Cada una hace avanzar el estado aleatorio de Rewards. Las cartas doradas normales de recompensa del jefe usan una probabilidad fija de carta rara. Aquí no se aplica directamente el ajuste de rareza acumulado con las recompensas normales. Pero los números aleatorios ya consumidos siguen influyendo en qué carta dorada concreta saldrá.

La ruta que seguiste, cuántos combates libraste, si activaste recompensas adicionales o conseguiste una reliquia que cambia las recompensas…

Todo eso puede influir en las cartas que recibas después del jefe. Consulta [[combat]] para los supuestos sobre recompensas.

Así que para responder el predictor no puede limitarse a «saltar al final del primer acto y echar un vistazo».

Necesita saber

> **cómo llegaste hasta aquí.**

### Al predecir más a fondo, lo que cuesta es reconstruir la historia

La dificultad de predecir un resultado no depende exclusivamente de

> lo lejos que esté del inicio.

Lo que más importa es

> **cuánto hay que saber del estado anterior para obtener ese resultado.**

Algo que sucede muy tarde pero usa su propio generador de números aleatorios (RNG) puede resultar facilísimo de predecir.

Y a la inversa, una recompensa del primer acto puede ser difícil de anticipar directamente si depende de todo el estado acumulado por el camino.

Ahora puedes consultar primero lo que ya sabemos en el [[analysis|análisis de semillas]]. Una vez dentro de una partida en solitario, desde el estado actual podemos calcular lo que conseguirás en el acto según la [[path-prediction|ruta que dibujes]] y las opciones que elijas. Las decisiones que aún no hayas tomado siguen en tus manos.

## Entonces, ¿el buscador siempre lo encuentra todo?

Quiero ayudarte a encontrar cuanto antes la semilla que de verdad te apetece jugar. Cada búsqueda abarca un intervalo. Primero usamos condiciones de bajo costo para descartar candidatas que claramente no sirven. Después comprobamos las restantes. «Confirmado» significa que el resultado superó la comprobación final del modelo para esa consulta. Si falta información para terminarla o decides omitirla, el resultado queda «Sin confirmar».

Pongamos un ejemplo en el que hay que elegir. Al buscar por mapa puedes activar el «Filtro rápido de mapas con pérdidas». Filtra primero con un mapa provisional y podría descartar semillas cuyo mapa final sí cumpliría las condiciones. Si quieres conservar esas oportunidades, déjalo desactivado y la búsqueda usará el mapa completo. Consulta [[map-generation|generación de mapas]].

Si combinas varias condiciones muy raras y la búsqueda no encuentra nada, mira primero qué intervalo se recorrió y de qué supuestos depende tu objetivo. Demostrar que no hay ni una sola coincidencia en todo el cielo es otra tarea. Consulta [[reading-guide]] y [[faq]].

## ¿Por qué dejé de adaptar RT2 a la versión 0.107?

Hay motivos técnicos y otros que tienen que ver con el tamaño del propio espacio de semillas.

En las versiones 0.107.1 y 0.108.0, que hemos comprobado, la semilla acababa convertida en un **valor raíz de 32 bits**.

El límite teórico era de solo

> **2³² ≈ 4290 millones.**

Desde la versión 0.109.0, las semillas normales usan un hash de 64 bits.

Pasamos de

> 4290 millones

a un espacio de valores raíz internos muchísimo mayor.

Para jugar con normalidad, 4290 millones ya son muchísimos.

Pero para un buscador como RT2, en el que vamos acumulando condiciones, enseguida se quedan cortos.

Supongamos que una condición se cumple, de media,

> una vez por cada diez millones de puntos de partida distintos.

Si añadimos más requisitos raros, quizá queden muy pocas oportunidades. Las condiciones no tienen por qué ser independientes, así que no podemos multiplicar las probabilidades sin más. Pero en el espacio antiguo, con un máximo de unos 4290 millones de valores raíz, que

> **no haya ni un solo resultado en todo el espacio**

es perfectamente imaginable. Alargar el texto de la semilla tampoco permite superar ese límite. Las versiones nuevas nos dan más oportunidades de explorar, aunque tampoco garantizan que toda combinación tenga solución.

Al mismo tiempo, en RT2 ya tenemos que mantener

> la búsqueda por GPU,
> predicciones cada vez más complejas de Neow y las reliquias,
> el multijugador,
> los mapas,
> la compatibilidad con entornos con mods,
> cada vez más condiciones que combinan varias mecánicas.

Llevar todo eso de vuelta a la versión 0.107 con plena compatibilidad sería muy difícil. Cambiar el algoritmo de hash sería solo una parte.

Tendríamos que volver a comprobar las interfaces, las listas de candidatos, el consumo de números aleatorios y las mecánicas de la versión antigua, adaptar el mod y mantenerlo a largo plazo.

Asumir todo ese trabajo de compatibilidad y mantenimiento para un espacio de semillas mucho menor, donde las combinaciones extremas pueden no tener solución…

> **A mí ya no me parece que compense mucho.**

Por eso ahora dedicamos la mayor parte del esfuerzo de RT2 a las versiones posteriores.

Las semillas de la versión 0.107 siguen teniendo su valor.

Lo que pasa es que, para una herramienta cuyo objetivo se orienta cada vez más a

> **«ayudar a los jugadores a encontrar semillas muy extremas y muy concretas»**,

el mayor espacio de semillas de las versiones nuevas es, en sí mismo, una parte muy importante.
