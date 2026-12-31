# Familias. Cómo agrupamos los cálculos relacionados

Mi objetivo a largo plazo es que cualquier cosa que un jugador sepa explicar que busca en una semilla se pueda buscar de forma rápida, correcta y cómoda. Para ello intento convertir esas peticiones en condiciones claras y compilarlas en cálculos que se puedan ejecutar a gran velocidad. Es una tarea a largo plazo. Hay que seguir de cerca las mecánicas del juego y las necesidades de los jugadores, mantener lo que ya funciona, cubrir lo que falta y optimizarlo. Las familias son una forma de organizar los cálculos para ir avanzando hacia esa meta.

## Una semilla y muchas preguntas

Puedes querer una reliquia al empezar, una carta en los primeros combates, un resultado concreto en un evento y, además, un mapa que se adapte a tu forma de jugar. Todo eso junto constituye una búsqueda de semillas.

A partir de la semilla, el buscador reconstruye los procesos aleatorios necesarios para responder a esas preguntas. A veces basta con una tirada. Otras veces hay que generar varias recompensas seguidas, barajar o recorrer la lista de candidatos. Para el mapa también hay que generar y ajustar las rutas. Cada cálculo tiene su método y su costo.

Algunas de estas tareas están muy relacionadas. Se pueden preparar juntas las condiciones de partida, continuar desde el punto donde quedó la secuencia aleatoria o comprobar varios objetivos con un solo cálculo. Agrupo esas observaciones y cálculos relacionados en una familia para procesarlos juntos.

Al decidir qué pertenece a cada familia tengo en cuenta los supuestos comunes, el uso de números aleatorios, el costo y lo que ocurre al jugar. Por eso las secciones de la interfaz no tienen por qué coincidir una a una con las familias. Por ejemplo, distintas familias pueden encargarse de lo que ofrece Neow, lo que contiene una cápsula y el total de cartas transformadas por varias vías. En cambio, podemos comprobar las reliquias de tienda y las demás bolsas de reliquias dentro de la misma familia.

## Dónde concentrar los esfuerzos de optimización

Las familias también nos dan una forma sencilla de organizar las mejoras. Podemos examinar el trabajo que hace una familia y decidir cómo cambiarlo dentro de ella.

¿Qué se puede preparar con antelación? ¿Qué cálculos aleatorios podemos evitar repetir? ¿Qué candidatos se pueden descartar antes? ¿Cómo conviene ejecutar ese trabajo en la CPU o la GPU? Ya sabemos dónde buscar las respuestas.

Así es más fácil ver qué cálculos nos hemos ahorrado y cuánto más rápida se ha vuelto la familia. Distintas combinaciones de filtros que utilicen ese cálculo se benefician de la misma mejora. Si ahora sale más a cuenta ejecutar esa familia, podemos reflejarlo también en el orden de ejecución y aprovecharlo en búsquedas posteriores.

Esto nos permite seguir optimizando a largo plazo en unidades de trabajo bien definidas. Por compleja que sea una condición, podemos volver a su familia y estudiar qué necesita realmente el cálculo y qué merece la pena mejorar.

## Compartir lo que ya sabemos y mantener independientes los cálculos de cada semilla

Por supuesto, los resultados de las familias están relacionados. Conseguir Rueda de plegaria al empezar cambia las recompensas de combate. La reliquia que salga de una cápsula también puede afectar a cálculos posteriores.

Si pides expresamente conseguir Rueda de plegaria al empezar, ya lo sabemos antes de buscar. La familia de recompensas de combate puede preparar sus cálculos dando por hecho que la llevas. La de Neow comprueba si la semilla permite de verdad ese inicio. Cada una sigue teniendo que avanzar sus secuencias aleatorias como corresponde.

Así podemos tener en cuenta toda la petición al preparar los datos y mantener en lo posible la independencia de los cálculos semilla a semilla. Cada familia reconstruye el estado que necesita a partir de la misma semilla y los supuestos preparados. Lo que se pasan las familias normales entre sí es, sobre todo, la identidad de las semillas que siguen en pie.

Esto también da margen para cambiar el orden. Si la familia de combate ya sabe que tienes que conseguir Rueda de plegaria, no necesita esperar a que la de Neow termine de calcular cada semilla solo para enterarse de ese requisito. Al final, una misma semilla y un mismo conjunto de decisiones compatibles tienen que cumplir la petición completa.

## ¿Hasta dónde hay que calcular el contenido de una cápsula?

También puedes pedir una cápsula al empezar sin tener en mente ninguna reliquia concreta. Para filtrar después las recompensas de combate hay que saber qué te dio la cápsula en esa semilla. En solitario, aunque no hayas incluido Rueda de plegaria en las condiciones, si la consigues cambia el número de grupos de cartas. Qué datos hace falta conservar depende de lo que pregunten los filtros siguientes. Consulta [[combat-rarity-relics|cartas raras y reliquias que cambian las recompensas]].

Por eso una familia puede reproducir una acción anterior. Una recogida concreta puede enlazar varios cálculos. A veces basta con saber cuántos pasos avanzó la secuencia aleatoria. Otras hay que generar todas las opciones para saber con qué resultado continuar. Lo que ya indicaste expresamente se puede aprovechar al preparar esos cálculos.

## Qué comprobar primero depende del costo y de cuántas semillas se descarten

Con las familias podemos filtrar cada semilla por etapas. En cuanto se demuestra que una candidata no sirve, se descarta y las familias posteriores solo procesan las restantes.

Que un filtro descarte muchísimo no implica que convenga aplicarlo primero. Supongamos que comprobar una semilla con A cuesta 1 unidad de cálculo y descarta nueve de cada diez. B cuesta 10 unidades y descarta noventa y nueve de cada cien. En el caso sencillo de dos filtros independientes con costos casi constantes, sale más barato dejar que A descarte la mayoría y aplicar B al pequeño grupo restante.

Podemos expresarlo así.

```text
c = costo de procesar una entrada en una etapa
s = proporción que sigue adelante
1-s = proporción descartada

Coste por descarte = c / (1-s)
```

Cuanto menor sea el valor, menos cálculo se espera gastar por candidato descartado y más conviene adelantar esa comprobación. El planificador (Planner) puede usar estos datos para decidir el orden paso a paso y dejar la mayor parte de la lógica de las condiciones complejas y las optimizaciones concretas dentro de cada familia.

En la práctica también hay que considerar las condiciones ya superadas, la diferencia entre procesar todas las entradas o unas pocas candidatas dispersas y las limitaciones de las combinaciones ya implementadas. Este modelo sencillo pretende dar un orden razonable y útil. No garantiza el mejor orden posible para todas las relaciones entre condiciones y todos los equipos.

## Estimar y comprobar para que la búsqueda funcione mejor

Estimar el costo de las familias debe servir ante todo para que las búsquedas funcionen mejor. Así damos un lugar adecuado a los cálculos más rentables y aprovechamos pronto las nuevas mejoras. Una estimación aproximada con fundamento puede bastar. La falta de una estimación tampoco debería impedir una búsqueda que se puede ejecutar.

La probabilidad de una condición, la proporción de semillas que supera una familia y el tiempo restante estimado (ETA) responden a preguntas distintas. Lo rara que sea la combinación completa puede tener poco que ver con cuántas candidatas descarte una familia por adelantado. Para saber cuánto falta hay que tener en cuenta el plan de ejecución elegido. Podemos seguir afinando el tiempo estimado, pero ante todo es una orientación. No tendría sentido exigir una estimación de costo previa para cada combinación de condiciones y ajustes solo para ganar precisión.

Las semillas que pasan los filtros rápidos de las familias aún se comprueban con la petición completa y los supuestos indicados. Solo se marcan como confirmados los resultados que podemos verificar. Los candidatos sin confirmar conservan su estado. Si activas el [[map-generation|filtro rápido de mapas con pérdidas]], pueden perderse algunas semillas por el camino. Las que quedan se comprueban como siempre con el mapa completo.

Las familias nos permiten seguir mejorando los cálculos de forma sostenida y explicar con claridad qué ganamos y qué sacrificamos en cada decisión. A medida que crezcan las mecánicas del juego y las necesidades de los jugadores, seguiré completando y mejorando estas familias para convertir cada vez más peticiones en filtros realmente útiles.
