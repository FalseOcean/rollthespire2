# Predicción de acciones

Al principio no pensaba hacer predicciones durante la partida. Luego, mientras jugaba, cada vez se me ocurrían más cosas que quería consultar. También me apetecía conectar en un mismo mod la búsqueda de semillas, el análisis y las acciones dentro de la partida. Así que acabé haciendo mi propia versión.

Yo uso el modo completo. Para el modo justo me inspiré en Random Foreseer e intenté limitarlo a las acciones que se pueden probar varias veces guardando y cargando la partida.

Puedes configurarlo por separado para solitario y multijugador. Los ajustes anteriores a la actualización se conservan para solitario. En multijugador empieza desactivado.

- **Desactivado** oculta la vista previa de los resultados de las acciones.
- **Justo** solo muestra acciones que puedes repetir en la sala actual tras cargar. En multijugador se tiene en cuenta si el anfitrión puede cargar la partida y el grupo volver a intentarlo. Por ejemplo, se puede repetir una disputa por un cofre con los mismos votos. Se ocultan predicciones como la sala siguiente o la caída de pociones tras el combate.
- **Completo** muestra todas las vistas previas compatibles. Si también usas Random Foreseer, al evitar duplicados automáticamente se tiene en cuenta qué opciones tienes activadas en ese mod.

## De qué acciones verás el resultado

La predicción lee la situación actual. Si encadenas acciones, la primera decisión ya ha cambiado el punto de partida de la siguiente. Revisa la predicción con el nuevo estado. Lo que ya se pueda determinar se muestra de inmediato. Los efectos posteriores dependerán de lo que pueda calcular el modelo.

Doy prioridad a resultados relativamente estables que ayuden a decidir. Si algo puede cambiar fácilmente y rara vez influye en la decisión, me planteo si merece la pena dedicarle tanto trabajo. Consulta [[top-bar|predicciones de la barra superior]] y [[mods|mods]].
