# Cuándo aparece un evento y qué indica su posición en la cola

Predecir la cola de eventos de cada acto para una semilla cuesta relativamente poco y resulta muy útil. Pero para saber si te encontrarás con un evento concreto en la primera interrogación hacen falta otros cálculos. La interrogación debe convertirse primero en una sala de evento. Luego el juego se salta los eventos de la cola que ya visitaste o cuyos requisitos no cumples en ese momento. Por eso el evento en la posición N de la cola no tiene por qué salir en la interrogación número N.

También influye la ruta. Hay caminos sin interrogaciones y otros con muy pocas. Que el evento esté en la cola no garantiza que vayas a encontrarlo tomes el camino que tomes. Para los que dependen de lo vivido hasta entonces, también hace falta saber cuánto oro y cuánta vida tendrás, qué cartas llevarás y qué eventos habrás visitado. Incluir todo eso en una búsqueda a gran velocidad supone un costo adicional.

Por eso decidí que para buscar eventos concretos el filtro ofreciera información sobre la cola. Reconstruye el orden de los candidatos con la configuración actual, tiene en cuenta la posición de los eventos del inicio correspondiente y descarta los que ya se sabe que no son válidos por requisitos fijos. Los requisitos que dependen de tu estado futuro quedan a tu criterio. Creo que esto ya ayuda bastante a buscar oportunidades. Para saber si podrás aprovecharlas hay que mirar también el mapa y cómo avanza tu partida. Cada acto tiene su propia cola, aun cuando comparta candidatos con otros actos.

## Filtrar primero el tipo de sala de las interrogaciones

A veces te basta con evitar que las primeras interrogaciones se conviertan en combates o cofres. En la página de eventos puedes pedir que **la interrogación número 1 del primer acto, las 2 primeras o las 3 primeras sean todas salas de evento**.

Se calculan en el orden en que entras en ellas y se ignoran las restricciones de sala que imponen las tiendas contiguas. Solo se cuenta {{relic:JUZU_BRACELET}} si indicas expresamente que la consigues al empezar. En multijugador basta con indicarlo para uno de los puestos. No se simula que la consigas o la pierdas por el camino.

Al cambiar de acto se reinician las probabilidades de los tipos de sala, pero la secuencia aleatoria de las interrogaciones continúa donde se quedó en el acto anterior. En el segundo y el tercer acto las salas dependerán de cuántas interrogaciones hayas visitado antes. Por eso solo incluí esta condición en el filtro del primer acto. Con la semilla en la mano, puedes elegir las rutas de los actos anteriores en el [[map|mapa]] y consultar el resultado.

El filtro responde a la pregunta «¿En qué tipo de sala se convierte primero la interrogación?». Para saber si hay suficientes interrogaciones en el mapa y si podrás encontrar el evento que quieres, tendrás que comprobar la ruta y los requisitos del evento.

Consulta [[events|eventos]] para los filtros y [[map|mapa]] para usar el mapa de la información de la semilla.
