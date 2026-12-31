# ¿Basta con una ruta o deben cumplirlo todas?

«Quiero una ruta con 5 enemigos élite» y «Vaya por donde vaya, quiero pasar como mucho por 1 hoguera y 3 enemigos élite» son peticiones distintas. Para la primera basta encontrar una ruta. Para la segunda hay que comprobarlas todas. Se cuentan rutas completas desde el inicio hasta el jefe. Los 5 enemigos élite pueden estar repartidos por el camino.

## El mínimo, el máximo y el sentido de la comparación

La **cantidad garantizada (Guaranteed)** es el mínimo entre todas las rutas completas. El **máximo alcanzable (Reachable Max)** es el máximo entre esas rutas. Al combinar cada valor con «al menos» o «como máximo» se determina si la condición se exige en una ruta o en todas.

| Condición | Qué significa |
| --- | --- |
| `Cantidad garantizada ≥ K` | Todas las rutas pasan por al menos K nodos del tipo indicado |
| `Cantidad garantizada ≤ K` | Hay una ruta que pasa como máximo por K nodos del tipo indicado |
| `Máximo alcanzable ≥ K` | Hay una ruta que pasa por al menos K nodos del tipo indicado |
| `Máximo alcanzable ≤ K` | Todas las rutas pasan como máximo por K nodos del tipo indicado |

Para buscar una ruta con 5 enemigos élite, pide que el máximo alcanzable de enemigos élite sea al menos 5. Para que ninguna ruta supere 1 hoguera y 3 enemigos élite, limita los máximos alcanzables a 1 y 3 respectivamente.

En el modo habitual puedes fijar un objetivo de cantidad por acto y pedir un mínimo de enemigos élite, hogueras o interrogaciones. «Total de los tres actos» suma los máximos alcanzables del mismo tipo de nodo en los tres actos de una semilla. Puedes combinarlo con los objetivos por acto.

## Pasar por distintos tipos de sala en una misma ruta

Un mapa puede tener una ruta con 5 enemigos élite y otra con 4 hogueras. Aunque se cumplan ambos máximos, queda por ver si puedes visitar esas salas en una misma ruta. Para exigirlo, selecciona un acto y abre «Dibujo avanzado». La ruta dividida en grupos pasa a ser el objetivo del acto. También puedes seguir filtrando por propiedades del mapa.

Por ejemplo, quiero visitar una tienda y luchar contra dos enemigos élite antes de ir a una hoguera. Me da igual el orden de la tienda y los combates. Arrastro la tienda y los dos nodos de enemigo élite, los encierro en un grupo y coloco la hoguera aparte, después. Solo una hoguera posterior a las tres salas del primer grupo sirve para el segundo. Entre ellas puede haber combates normales, interrogaciones y otras salas. Los dos enemigos élite deben ocupar nodos distintos. El combate normal fijo del principio y la hoguera fija antes del jefe no cuentan para los nodos dibujados a mano. Los cofres quedan fuera del orden. Si hay coincidencia, puedes ver en el resultado la ruta que cumple las condiciones.

## Combates normales inevitables al empezar

Esta propiedad cuenta cuántos combates normales consecutivos son inevitables al inicio. Un valor de 6 significa que, elijas el camino que elijas, empezarás por seis salas de combate normal. La primera sala de otro tipo interrumpe la secuencia.
