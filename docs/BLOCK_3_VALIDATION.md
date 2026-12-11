# Validación física del bloque 3

Cada fase se verifica con pruebas automatizadas y PCM sintético. Una comprobación física intermedia requiere que sea imprescindible para resolver una duda de viabilidad y que el propietario la autorice.

**3G: validación funcional realizada; cierre provisional con evidencias y pruebas prolongadas pendientes**.

Las secciones de 3A a 3E conservan el registro previo a la batería integral. El [registro del cierre provisional](#registro-del-cierre-provisional-de-3g) recoge los resultados comunicados y los requisitos vigentes de aceptación.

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

## Batería integral de 3G

El procedimiento siguiente se conserva como referencia para las comprobaciones físicas y la documentación de evidencias. Los resultados comunicados y los pendientes figuran al final de esta batería.

### Preparación y registro

1. Confirma la autorización de 3G, el SHA de la compilación, Windows 11 x64, controladores, tipo de conexión y un mínimo de dos salidas físicas distinguibles. Para cuatro copias hacen falta cinco endpoints de reproducción activos. Usa dos aplicaciones con sonidos locales distinguibles y una aplicación multiproceso con un hijo de audio identificable.
2. Anota por separado los roles y asignaciones por aplicación, formatos, porcentajes y silencios de partida. Mantén niveles bajos, retira los auriculares durante cambios de configuración y evita contenido personal. Deja una salida original y destinos sin audio de las aplicaciones seleccionadas durante la prueba de aislamiento.
3. Ejecuta las regresiones de Inicio, Mezclador y enrutamiento primero en arranque normal. Comprueba que Duplicación permite preparar una selección y no permite abrir una captura. Para el resto compila mediante los comandos del README e inicia una sesión de prueba con `--validate-duplication`.
4. Por caso, anota bloque, método, origen, número y clase de destinos, marcas de tiempo, expectativa, resultado, código si hay error y restauración efectuada. Clasifica el resultado como **aprobado**, **fallido**, **pendiente por equipo/permiso** o **pendiente instrumental**. Conserva métricas agregadas y omite identificadores de usuario y audio grabado.
5. Agrupa A–C en una sesión ordinaria, D–J en una sesión de validación con salidas cableadas, y K–O en otra sesión con medidas y acciones del sistema. Empieza cada incidente con las copias verificadas a bajo nivel. Si oyes realimentación, distorsión grave o un aumento inesperado, detén las copias y marca el caso como fallido.

| Bloque y entorno | Pasos | Resultado esperado y aceptación |
| --- | --- | --- |
| A. Dispositivos · físico | En Inicio compara entradas y salidas con Configuración. Varía unos puntos el volumen, silencia y restaura un endpoint. Cambia roles uno a uno y reconecta una salida prescindible. | Inventario y valores efectivos coinciden, las otras tarjetas responden y quedan restaurados los valores y roles anotados. |
| B. Mezclador · físico | Usa dos aplicaciones, una salida por filtro y un grupo multisesión si está disponible. Ajusta volumen y silencio de una sesión y un grupo, revisa medidores, minimiza y cierra una aplicación. | Se actualizan sólo las sesiones compatibles dentro del alcance visible. Los estados mixtos y la retirada del proceso son correctos. |
| C. Enrutamiento individual · físico y compilación compatible | Consulta Chrome. Si ya está autorizada la escritura en esa compilación, alterna el destino y restaura la preferencia. Repite lectura con otra aplicación y comprueba la alternativa oficial. | Sólo la asignación autorizada cambia. Consola y Multimedia reflejan la operación. Comunicaciones, volumen y otras aplicaciones conservan sus estados. |
| D. Duplicación de dispositivo · físico | Arranca explícitamente una copia con dos endpoints. Comprueba mezcla, original y copia. Intenta elegir el mismo ID como destino. Cambia la salida predeterminada desde Windows con ambos endpoints disponibles. | La copia usa sólo el origen seleccionado y el ID repetido queda bloqueado. El cambio de predeterminado no cambia por sí mismo el origen configurado. |
| E. Varias salidas · físico y dependiente de hardware | Repite con dos, tres y cuatro destinos. Combina 44,1 y 48 kHz, mono y estéreo, y prueba un formato incompatible cuando esté disponible. Repite con otro tipo de conexión o controlador si el equipo lo permite. Detén una copia y luego la última. | Todas las salidas compatibles suenan antes de la parada. El destino incompatible o detenido queda identificado y sus vecinos continúan. Al perder la última, termina la captura. |
| F. Ganancia y silencio · físico | Comprueba 10 % por copia nueva, los dos niveles combinados y el silencio individual y general. Restaura niveles seguros manteniendo un silencio, cambia niveles rápidamente y simula la pérdida de un destino. | Los porcentajes y silencios se mantienen en el ámbito previsto. Las transiciones carecen de saltos audibles y el fallo no sube el volumen del original ni de las copias activas. Usa señal baja para comparar extremos. |
| G. Sincronización · físico e instrumental | Con dos salidas cableadas, compara tres perfiles, compensación y retardos de 0, 50 y 150 ms. Usa una señal local con pulsos repetidos y referencia común. Registra diferencias temporales sin guardar PCM. | Sin cortes repetidos en régimen estable. La ocupación permanece acotada. Los incrementos de retardo son distinguibles dentro de la resolución declarada del instrumento. Anota desfase y su evolución. |
| H. Captura por aplicación · físico y dependiente de aplicaciones | Repite los pasos de 3E con dos sonidos distinguibles, cambia el hijo que reproduce, pausa y cierra la aplicación. Repite con una terminación inesperada autorizada y reinicia el proceso de prueba. | La copia contiene únicamente audio del árbol elegido. El original y la otra aplicación siguen en sus rutas. El silencio temporal mantiene la sesión. La terminación detiene las copias y el nuevo PID exige selección. |
| I. Desconexiones e invalidaciones · físico | Retira un destino, luego todos, y en otro ciclo el origen. Repite deshabilitando una salida prescindible. Prueba cambio de formato compatible e incompatible durante la copia y retirada durante la preparación. | Fallo aislado del destino y parada completa ante pérdida del origen o del último destino. Ningún destino se sustituye por el predeterminado ni se activa por reconexión. |
| J. Recuperación · físico y algunas operaciones dependientes de permisos | Reconecta una salida estable y vuelve a iniciar manualmente. Si una parada queda pendiente durante un ensayo, intenta iniciar en otra instancia y registra el resultado. Si el propietario dispone del permiso y autoriza interrumpir el servicio de audio, detén y vuelve a iniciar el servicio mediante Windows en una sesión separada. Repite con ambos modos de captura. | Mientras se liberan recursos, se rechaza otro inicio, incluida otra instancia. Si la espera supera el plazo, se muestra la detención pendiente hasta que Windows devuelva el control. Restaurar el servicio o el dispositivo no inicia capturas. Tras liberar y revalidar, la orden explícita reabre los flujos correctos. Cuando falte permiso, conserva la evidencia simulada y marca pendiente el caso físico. |
| K. Suspensión · físico | Suspende desde Windows con copias activas. Reanuda el equipo y observa el estado antes de tocar los controles. Repite durante preparación si es reproducible. | Cese de todas las copias y ausencia de reproducción automática al reanudar. Se puede recuperar manualmente tras la limpieza. |
| L. Cierre · físico | Cancela durante la preparación, también en modo aplicación si se reproduce la espera de activación. Comprueba el efecto de una respuesta tardía si ocurre. Cierra AudioControl con una y cuatro copias y durante la preparación. Vuelve a abrir y observa el proceso y el audio original. | La ventana sigue actualizándose durante la espera. Una activación tardía tras cancelar no deja una copia activa. El proceso termina al liberar los recursos, el original sigue y el siguiente arranque no captura. Si la activación tardía no se reproduce, el caso queda pendiente en hardware. |
| M. Rendimiento · instrumental | Mide el mismo host con uno y cuatro destinos en cada modalidad, 12 s de estabilización y 10 s de observación. Registra RAM residente, privada, CPU, hilos, manejadores, inicio, parada, colas, descartes y errores. | Registra medianas o rangos y condiciones. Compáralos con la simulación identificando las diferencias de hardware y carga. Toda cola respeta el máximo configurado y la parada libera los recursos observables. |
| N. Estabilidad prolongada · físico e instrumental | Mide al menos 30 min por escenario principal. Anota cada 5 min ocupación, cortes, deriva, RAM privada, hilos y manejadores. Al terminar repite ciclos manuales, incluyendo un fallo y recuperación. | No se observan interrupciones recurrentes, reinicios espontáneos, trabajadores persistentes tras la parada ni crecimiento sostenido sin estabilización. Repite discrepancias antes de cerrar el bloque. |
| O. Seguridad, privacidad y accesibilidad · físico y observación local | Intenta seleccionar AudioControl y un destino original del árbol. Revisa los archivos locales, ejecuta sin privilegios adicionales, repite el arranque normal y recorre controles con teclado, lector, español/inglés y tema claro/oscuro. | Se bloquean selecciones inseguras. Existen sólo diagnósticos acotados y sin PCM o datos de procesos. La interfaz básica explica el estado y la profesional muestra códigos. No se requieren cambios automáticos del sistema ni conexiones del motor. |

Al finalizar, restaura manualmente las preferencias y niveles que se hayan cambiado, comprueba los originales y vuelve a Inicio, Mezclador y Configuración para verificar que sus controles siguen respondiendo. Conserva la lista de pendientes. La aceptación física de 3G requiere los resultados del propietario y la resolución documentada de los fallos que afecten a seguridad, aislamiento, continuidad o recuperación.
## Registro del cierre provisional de 3G

### Resultados físicos comunicados por el propietario

El propietario comunicó **269 comprobaciones físicas positivas**. Las observaciones físicas de este registro proceden del propietario. El agente ejecutó la verificación técnica automatizada sobre el código de `3681b84`.

| Bloque | Positivas comunicadas | Estado |
| --- | ---: | --- |
| A. Dispositivos | 15/15 | Comprobaciones comunicadas positivas |
| B. Mezclador | 16/16 | Comprobaciones comunicadas positivas |
| C. Enrutamiento individual | 16/16 | Comprobaciones comunicadas positivas |
| D. Duplicación de dispositivo | 17/17 | Comprobaciones comunicadas positivas |
| E. Varias salidas | 18/18 | Comprobaciones comunicadas positivas |
| F. Ganancia y silencio | 24/24 | Comprobaciones comunicadas positivas |
| G. Sincronización | 19/19 | Validación parcial. Pendiente de evidencia instrumental |
| H. Captura por aplicación | 26/26 | Comprobaciones comunicadas positivas |
| I. Desconexiones e invalidaciones | 23/23 | Comprobaciones comunicadas positivas |
| J. Recuperación | 22/22 | Validación parcial. Pendiente de evidencia sobre el servicio de audio |
| K. Suspensión | 17/17 | Comprobaciones comunicadas positivas |
| L. Cierre | 20/20 | Comprobaciones comunicadas positivas |
| M. Rendimiento | 8/8 | Validación parcial. Pendiente de repetición y métricas |
| N. Estabilidad prolongada | Aplazado | Pendiente en la fase final del desarrollo |
| O. Seguridad, privacidad y accesibilidad | 28/28 | Comprobaciones funcionales comunicadas positivas |

### Rendimiento físico comunicado

Las mediciones se realizaron tras 12 segundos de estabilización y aproximadamente 10 segundos de observación.

| Escenario | RAM media (MiB) | RAM máxima (MiB) | Memoria privada (MiB) | CPU (ms) | CPU del equipo (%) | Hilos | Handles |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M1 Reposo | 163,59 | 164 | 125,21 | 0 | 0 | 20–21 | 727–730 |
| M2 Dispositivo, 1 destino | 212,23 | 212,71 | 152,91 | 187,5 | 0,116 | 23–24 | 820–823 |
| M3 Dispositivo, 4 destinos | 219,73 | 219,74 | 160,22 | 125 | 0,077 | 23 | 853 |
| M4 Aplicación, 1 destino | 222,24 | 222,70 | 162,13 | 93,75 | 0,058 | 16–20 | 761–769 |
| M5 Aplicación, 4 destinos | 226,80 | 226,80 | 167,32 | 0 | 0 | 17 | 759 |
| M6 Tras detener | 227,96 | 227,96 | 164,39 | 0 | 0 | 16 | 778 |

El propietario confirmó reproducción activa en todos los escenarios correspondientes, incluidos los cuatro destinos de M5, ausencia de cortes o distorsiones, ocupación acotada de búferes y ausencia de descartes recurrentes. M5 requiere repetición porque registró 0 ms de CPU. M6 conserva 39,18 MiB de memoria privada adicionales respecto a M1. Estas mediciones no demuestran ni descartan fugas de memoria. Faltan tiempos físicos de inicio y parada y métricas numéricas de búferes. Los valores se limitan al equipo medido.

### Seguridad, privacidad y accesibilidad

El propietario confirmó las 28 comprobaciones de O.

- Funcionamiento sin privilegios administrativos y sin capturas automáticas. Duplicación bloqueada en el modo normal e inicio manual en el modo de validación.
- Protección contra autocaptura, selección del mismo dispositivo, selección del destino original de la aplicación e identidades ambiguas.
- Ganancia inicial del 10 % y conservación de dispositivos predeterminados, volúmenes y silencios.
- Almacenamiento local y funcionamiento sin Internet.
- Navegación por teclado, foco visible y compatibilidad funcional inicial con Narrador.
- Español e inglés, temas claro y oscuro, estados de error comprensibles, funcionamiento de todas las secciones y restauración de ajustes.

La inspección comunicada encontró `preferences.json` (50 bytes) y `logs/errors.log` (657 bytes), con un total observado de 707 bytes. En la carpeta inspeccionada no se encontraron grabaciones ni volcados PCM. La consulta puntual de conexiones TCP no devolvió resultados. El alcance se limita a estas comprobaciones funcionales y observaciones locales.

### Registro de errores observado

El propietario inspeccionó `errors.log` y comunicó seis entradas.

| Entradas | Evento | Estado | Motivo | Recuperación |
| ---: | --- | --- | --- | --- |
| 3 | `Source.Open` | `Stopping` | `ProcessIdentityChanged` | Sin dato comunicado |
| 2 | `Engine.Recovery` | `Error` | `ProcessIdentityChanged` | `recovery=False` |
| 1 posterior | `Engine.Recovery` | `Running` | `None` | `recovery=True` |

En las entradas inspeccionadas no se observaron nombres de aplicaciones, PID, rutas personales ni contenido de audio. Los eventos son compatibles con las pruebas de cambios de identidad y recuperación. Falta correlación demostrada con una prueba concreta. Los dos intentos fallidos quedan registrados como observaciones y su clasificación como defectos requiere evidencia adicional.

### Requisitos pendientes de aceptación definitiva

Estos requisitos siguen abiertos para la aceptación definitiva del bloque 3 y el lanzamiento comercial. Por decisión expresa del propietario, las pruebas prolongadas se trasladan a la fase final del desarrollo, antes del lanzamiento comercial.

- **G. Sincronización.** Medir instrumentalmente la latencia acústica y el desfase real entre dispositivos con una referencia común. Documentar el método, la resolución y los valores obtenidos.
- **J. Recuperación.** Aportar evidencia de la interrupción y restauración autorizadas del servicio de audio en ambos modos. Las respuestas positivas del formulario no establecen que se haya realizado esa intervención.
- **M. Rendimiento.** Repetir M5, medir los tiempos físicos de inicio y parada, registrar métricas numéricas de búferes y dar seguimiento a memoria, hilos y handles.
- **N. Estabilidad prolongada.** Ejecutar cuatro ensayos de 30 minutos, con dispositivo completo y aplicación individual, cada uno con un destino y con cuatro destinos. Tomar muestras cada cinco minutos y registrar interrupciones, deriva, memoria, hilos, handles y recursos nativos. Ejecutar ciclos prolongados de parada, recuperación y reinicio.

### Verificación técnica ejecutada por el agente

La restauración bloqueada y la compilación Release finalizaron correctamente. La compilación tuvo 0 advertencias y 0 errores. Pasaron las 326 pruebas automatizadas, con 0 fallos y 0 omisiones. La auditoría de NuGet de dependencias directas y transitivas quedó bloqueada por la denegación del socket a `api.nuget.org:443` y produjo avisos `NU1900`. La auditoría de este cierre queda sin resultado.
