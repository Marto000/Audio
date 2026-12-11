# Validación física del bloque 3

Cada fase se verifica con pruebas automatizadas y PCM sintético. Las pruebas físicas exhaustivas se concentran en 3G. Una comprobación física intermedia requiere que sea imprescindible para resolver una duda de viabilidad y que el propietario la autorice.

## Comprobaciones físicas mínimas de 3A

El propietario confirmó las seis comprobaciones siguientes. El cierre automatizado de 3A se verificó con 216 pruebas y flujos simulados.

| Comprobación | Resultado comunicado por el propietario |
| --- | --- |
| Inicio manual | Completada |
| Reproducción del original | Completada |
| Reproducción secundaria simultánea | Completada |
| Ausencia de distorsión grave y realimentación observada | Completada |
| Parada sin interrumpir el original | Completada |
| Parada segura al desconectar el destino | Completada |

## Pendientes de 3A, trasladadas a 3G

- Comprobar la captura deshabilitada en el arranque ordinario y el rechazo físico de un origen que también se intenta seleccionar como destino.
- Validar niveles bajos, conservación de roles, volumen y silencio, pausa y reanudación del original y reinicio manual tras reconectar.
- Desconectar el origen, cerrar la aplicación con el motor activo, comprobar la liberación nativa y repetir los ciclos con diferentes controladores.
- Probar formatos reales 44,1/48 kHz, mono/estéreo, un formato incompatible y el efecto de distintas conexiones. Medir el retardo audible por separado de la ocupación de los búferes.
- Ejecutar al menos 30 minutos con dos salidas físicas. Registrar CPU, RAM, hilos, manejadores, faltas, descartes, cortes y deriva cada cinco minutos.
- Repetir Inicio, Mezclador y Configuración tras la prueba y confirmar la continuidad de sus controles.

Utilizar niveles bajos y una señal local autorizada. El par previsto es **LG ULTRAGEAR+** y **CORSAIR VIRTUOSO XT**. Si un perfil o formato impide la prueba, comenzar con dos endpoints cableados independientes. Anotar los valores del sistema antes de probar y restaurar los que se hayan cambiado manualmente. Iniciar AudioControl con `--validate-duplication` sólo en la prueba autorizada. Ante distorsión o realimentación, detener las copias y comprobar que el original sigue por su salida.

## Pendientes de 3B para 3G

| Comprobación | Estado |
| --- | --- |
| Dos, tres y cuatro destinos físicos distintos con una sola fuente y el original audible | Pendiente |
| Destinos mixtos de 44,1/48 kHz y mono/estéreo, con un destino incompatible aislado | Pendiente |
| Parada individual y general, y detención de la captura al finalizar la última copia | Pendiente |
| Desconectar un destino y verificar continuidad en las otras salidas | Pendiente |
| Desconectar el origen, o perder todos los destinos, y comprobar parada completa | Pendiente |
| Reconectar dispositivos y confirmar que las copias requieren un nuevo inicio manual | Pendiente |
| Cerrar AudioControl con varias copias, repetir ciclos y comprobar la liberación nativa | Pendiente |
| Medir cada salida con carga sostenida, observar desfases, faltas, descartes y uso de recursos | Pendiente |
| Confirmar límites de selección, navegación por teclado y regresión de controles ajenos a la duplicación | Pendiente |

Las pruebas automatizadas de 3B ya cubren la distribución, las conversiones, el desbordamiento aislado, el destino lento, los errores y los ciclos con adaptadores simulados. Este resultado corresponde a PCM sintético.

## Pendientes de 3C para 3G

| Comprobación | Estado |
| --- | --- |
| Verificar 0, 10, 50 y 100 % por copia y combinar general e individual con una señal conocida a bajo nivel | Pendiente |
| Confirmar que cada destino cambia de nivel de forma independiente, con una y cuatro salidas y el original intacto | Pendiente |
| Silenciar una copia, silenciar todas y reactivar. Confirmar que se conservan los porcentajes y el silencio individual al reactivar el general | Pendiente |
| Restaurar 100 % general y 10 % individual con silencios activos. Cerrar y abrir la aplicación para comprobar los niveles iniciales | Pendiente |
| Escuchar las transiciones con material controlado, incluidos cambios rápidos y pausas, y comprobar ausencia de clics audibles y saturación atribuible al PCM de la copia | Pendiente |
| Cambiar niveles durante preparación, reproducción, parada y desconexión. Confirmar que los controles de Windows conservan sus valores y no hay reinicios automáticos | Pendiente |
| Verificar acceso por teclado, estados y porcentajes en ambos idiomas y temas | Pendiente |

La cobertura automatizada de 3C usa PCM sintético. El resultado acústico, la latencia perceptible y el comportamiento con controladores y relojes reales se comprobarán en 3G.

## Comprobaciones físicas mínimas de 3D

El propietario confirmó 18 comprobaciones del ensayo, agrupadas en reproducción con y sin compensación, disponibilidad de los relojes, estabilidad inicial de la ocupación, ausencia de cortes o distorsión grave, ausencia de crecimiento perceptible del desfase, retardo adicional de 50 ms y restauración de los ajustes. El resultado corresponde a observaciones funcionales y auditivas comunicadas por el propietario.

## Pendientes de 3D para 3G

| Comprobación | Estado |
| --- | --- |
| Dos salidas cableadas independientes, relojes disponibles y estabilidad inicial con y sin compensación | Ensayo mínimo confirmado. Repetición prolongada pendiente |
| Comparar ocupación, faltas, descartes y corrección en reproducciones prolongadas | Pendiente |
| Comparar los tres perfiles y el retardo 0–150 ms con varios formatos y controladores | Pendiente |
| Medir objetivamente latencia acústica y desfase entre salidas con una referencia común | Pendiente |
| Probar cuatro destinos físicos, jitter, relojes degradados, rampas de volumen y reconexión con el motor activo | Pendiente |

La [comprobación mínima de 3D](AUDIO_SYNCHRONIZATION.md#validación-física-mínima) usa observación auditiva y métricas digitales. La prueba prolongada y la caracterización acústica instrumental se mantienen en 3G.

## Pendientes de 3E para 3G

1. Con dos salidas físicas distintas y una señal de nivel bajo, iniciar dos aplicaciones con sonidos distinguibles. Anotar la salida de cada una y preparar una salida secundaria libre.
2. Abrir AudioControl con `--validate-duplication`, elegir **Aplicación individual**, seleccionar el PID de una aplicación y pulsar **Iniciar duplicación**. Escuchar la copia y comprobar que contiene el audio de la aplicación elegida. Confirmar que la otra conserva su salida y que la aplicación elegida sigue oyéndose por su original.
3. Repetir con una aplicación multiproceso y distinguir el audio de los hijos del PID seleccionado de los flujos de otros árboles. Revisar la exclusión de candidatos ambiguos y empaquetados y el bloqueo de un destino original conocido.
4. Pausar la aplicación elegida, comprobar silencio temporal y reanudarla con el mismo PID. Probar ganancia, silencio, perfiles y estado de reloj. Revisar ausencia de realimentación y conservar niveles seguros.
5. Cerrar el proceso elegido y verificar que se para la copia. Volver a abrirlo y comprobar que el nuevo PID requiere otra selección explícita. Repetir ciclos, recuperar los ajustes originales y comprobar que la otra aplicación sigue en su salida.

Estas comprobaciones quedan pendientes. Los adaptadores simulados verifican el flujo de control y la distribución PCM.
