# Predicción de rutas trazadas. Recompensas y decisiones del camino

La predicción parte del estado actual de tu partida en solitario y calcula lo que puedes conseguir en el acto siguiendo la ruta que dibujes y las acciones que elijas.

Quise hacer esta función para planificar una semilla con facilidad. Pero si tuviera que indicar cada paso con todo detalle, en ese tiempo ya habría podido jugar yo mismo y rebobinar. Por eso puedes consultar primero lo que ya se sabe y completar las decisiones que influyen en el resultado cuando quieras comparar opciones.

## Probar una ruta en solitario

Abre el mapa del acto y dibuja hacia arriba desde el nodo actual con el pincel del juego. Pasa el cursor por el punto inicial para elegir un regalo. En los eventos puedes cambiar de opción. El cálculo empieza suponiendo que ganas los combates con normalidad. Si hace falta tomar una decisión antes de continuar, puedes volver al punto correspondiente desde la parte inferior y consultar mientras tanto el tramo que ya se pudo calcular.

Pulsa un piso bajo «Cartas doradas» para ir al grupo de recompensas correspondiente. Se cuentan los pisos con coincidencias y en uno puede haber varias cartas. Cambia a tu propia [[collections|colección de cartas]] para buscar justo las que te interesan. Pulsa «Guardar como referencia», borra un tramo y prueba el otro camino. La referencia conserva las recompensas y la mercancía que veías en ese momento. Si aún no se había calculado el tramo final, no des por hecho que faltan cartas.

## ¿Y si tengo Botas aladas?

Elígelas al empezar y traza una línea a un nodo de la fila superior que originalmente no estuviera conectado. Seguir las conexiones originales no gasta usos. Al cruzar de ruta, mira al lado cuántos te quedan. Si cambias la elección inicial, los nodos que ya no puedas alcanzar quedarán rodeados por un círculo discontinuo. Una vez que te pongas en marcha, la predicción continuará con los usos que te queden de verdad en el inventario.

## Dibujar rutas en la búsqueda y el análisis

En el [[analysis|análisis de semillas]], mantén pulsado el botón derecho del ratón para trazar una ruta. Suéltalo para ver la vista previa y después confirma la ruta. Dentro de la partida, «Plan del análisis» permite retomar el tramo del mismo mapa que aún sea accesible. Al adoptarlo tendrás que recorrerlo tú. Si te desvías, puedes retomarlo donde vuelvan a unirse los caminos.

El [[map-routes|dibujo avanzado de la búsqueda]] especifica por qué salas debe pasar una ruta. La comprobación sigue las conexiones originales del mapa sin dar por hecho que llevas Botas aladas.
