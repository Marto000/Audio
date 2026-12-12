# Motor experimental de duplicación

AudioControl copia en memoria la mezcla de una salida de reproducción o el audio del árbol de procesos de una aplicación verificada. Ambos modos admiten entre una y cuatro salidas secundarias activas. La reproducción original conserva su ruta. En desarrollo, Profesional y Desarrollador permiten preparar la selección con la captura deshabilitada. La distribución pública oculta la sección y bloquea la activación. El argumento `--validate-duplication` permite iniciar manualmente una prueba física después de la autorización del propietario.

## Arquitectura

```mermaid
flowchart LR
    A["Salida de origen"] --> B["Una captura WASAPI Loopback"]
    B --> C1["Conversión y búfer 1"] --> G1["Ganancia de la copia 1"] --> D1["Render WASAPI 1"]
    B --> C2["Conversión y búfer 2"] --> G2["Ganancia de la copia 2"] --> D2["Render WASAPI 2"]
    B --> CN["Conversión y búfer hasta 4"] --> GN["Ganancia de cada copia"] --> DN["Render WASAPI hasta 4"]
```

- **Core** expone la selección, la parada general e individual y una instantánea con estado, formato, error y métricas de cada endpoint. Sus tipos son independientes de Windows.
- **Audio** abre una captura compartida. Su trabajador distribuye cada paquete a la conversión y cola de cada destino. Cada render tiene su propio trabajador, formato y reloj de salida. Los bloqueos de cola son individuales y cubren sólo el trabajo PCM en memoria. Las llamadas nativas de apertura, escritura y cierre se ejecutan fuera de los bloqueos de cola.
- **App** reutiliza la instantánea del monitor de dispositivos. Permite añadir y retirar destinos con el motor detenido y detener cada copia durante la ejecución. El Dispatcher actualiza los estados y las métricas y no procesa PCM.

Los trabajadores adquieren y liberan sus referencias COM en el mismo hilo. El mutex local conserva exclusión entre instancias de AudioControl en la sesión de Windows, también durante el cierre. La enumeración MMDevice verifica identidad canónica, estado activo y dirección render. La selección rechaza IDs repetidos y el origen como destino. La apertura conserva el formato exacto de `GetMixFormat` de cada salida y usa interfaces públicas. [Captura loopback](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) · [IAudioRenderClient](https://learn.microsoft.com/windows/win32/api/audioclient/nn-audioclient-iaudiorenderclient) · [Formato de mezcla](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getmixformat)

## Formatos

| Aspecto | Formato admitido en captura y reproducción |
| --- | --- |
| Frecuencia | 44,1 o 48 kHz. Conversión con interpolación lineal y fase fija entre paquetes. La relación puede ajustarse por destino en 3D. |
| Canales | Mono o estéreo. Mono se replica en L/R. Estéreo a mono usa la media de L/R. |
| PCM entero | Little endian, con signo de 16, 24 o 32 bits. Se acepta además PCM de 24 bits válidos alineados a la izquierda en un contenedor de 32 bits. |
| IEEE Float | 32 bits. Las muestras no finitas se tratan como cero y los valores finitos se limitan antes de aplicar la ganancia. |
| WAVEFORMATEXTENSIBLE | Subtipo PCM o IEEE Float. Máscara sin especificar, canal central mono o L/R estéreo. Se comprueban los bits válidos y la alineación de trama. |

El formato de mezcla de cualquiera de las salidas puede impedir el inicio del origen o únicamente de ese destino. En particular, 96 kHz, multicanal, máscaras distintas, codificación comprimida y passthrough quedan fuera de los formatos admitidos. La interpolación lineal no incluye un filtro antialias dedicado. La validación física evaluará artefactos y continuidad. Cada render solicita 40 ms y utiliza la capacidad devuelta por WASAPI. Las capturas de dispositivo y proceso se inicializan en compartido por eventos con duración y periodicidad cero. [Inicialización de WASAPI](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize)

El trabajador de captura drena ráfagas en grupos de hasta 16 paquetes, sin dormir mientras haya datos. Al vaciarse espera el evento de WASAPI o la cancelación, con respaldo a los 10 ms. Libera el evento después del cliente. Rechaza paquetes que excedan la capacidad o carezcan de datos sin marca de silencio y devuelve los cuadros adquiridos incluso al fallar. [WAVEFORMATEXTENSIBLE](https://learn.microsoft.com/windows-hardware/drivers/ddi/ksmedia/ns-ksmedia-waveformatextensible) · [IAudioCaptureClient::GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer)

## Límites, métricas y ciclo de vida

- Sin retardo manual, cada cola conserva hasta **200 ms**, como máximo **9.600 cuadros o 75 KiB** en flotante estéreo. Cuatro colas suman **38.400 cuadros y 300 KiB** en ese formato. Desde 9A el bloque temporal de salida se acota a la menor capacidad entre el render y su cola. [Presupuesto PCM](AUDIO_SYNCHRONIZATION.md#perfiles-y-memoria) Los búferes nativos de Windows, las pilas de hilos y las estructuras de control tienen su propio coste.
- El máximo de cuatro acota la memoria, el número de trabajadores y el coste de convertir cada paquete en el hilo de captura. El límite se gobierna en `DuplicationEngine` y la interfaz lee el límite del contrato. Antes de aumentarlo, volver a calcular el presupuesto de PCM y medir carga, pérdida de cuadros, latencia, recuperación y cierre con el nuevo número de salidas físicas.
- Cada destino reúne 25, 45 o 65 ms de cuadros según el perfil, más su retardo manual, antes de emitir muestras de la copia. Si faltan cuadros, completa con silencio y vuelve a llenar la cola. Si se llena, descarta sus cuadros más antiguos. Una discontinuidad de captura vacía las colas y reinicia sus interpoladores. El nivel inicial por destino es como máximo **0,10** en amplitud, equivalente a **−20 dB**.
- Una copia lenta puede acumular faltas o descartes propios. Un fallo de render o desconexión detiene esa copia, muestra su error y mantiene las demás. Si falla el origen o terminan todas las copias, se cierra la captura. La parada general y el cierre de ventana esperan el desmontaje de los trabajadores. Un controlador atascado en una llamada nativa puede retrasar el cierre general.
- Las métricas por salida muestran ocupación y capacidad, faltas, desbordamientos, cuadros descartados, cuadros de silencio añadidos y errores. La vista general muestra el formato del origen, el tiempo y los errores de captura. La ocupación describe la cola interna. El retardo audible incluye también Windows, los controladores y los dispositivos.

## Ganancia digital en 3C

El volumen general empieza al 100 % y cada destino nuevo al 10 %. La ganancia por copia es el producto de esos dos niveles normalizados y se limita a la unidad. Si el nivel es cero o cualquiera de los silencios está activo, el objetivo es silencio digital. El volumen seleccionado se mantiene al silenciar. Restaurar los niveles devuelve primero cada copia al 10 % y después el general al 100 %. Los silencios conservan su estado.

El capturador distribuye el PCM sin aplicar los niveles. Las colas conservan muestras sin escalar. Cada trabajador lee el ajuste general y el individual una vez por bloque al renderizar y aplica su ganancia por cuadro, usando el mismo multiplicador para todos los canales. Un ajuste nuevo sustituye al anterior en memoria y se toma en el siguiente bloque. El control de volumen carece de cola de comandos y las lecturas no requieren bloqueo.

Un cambio recorre una rampa lineal de **10 ms**, 441 cuadros a 44,1 kHz o 480 cuadros a 48 kHz. Los cambios durante la rampa parten del último valor aplicado. El silencio que completa los cuadros ausentes también hace avanzar la rampa. La interfaz muestra la ganancia efectiva **objetivo**. Los cuadros ya entregados al búfer nativo conservan su nivel. La rampa opera sobre los cuadros que se iban a reproducir y mantiene los tamaños de cola, el prellenado y los flujos de WASAPI.

Los niveles no finitos se tratan como cero y los porcentajes finitos se limitan a 0–100. Las muestras se limitan al rango de amplitud unitaria y se saturan al intervalo válido al codificar PCM entero. Este límite protege el PCM que genera la copia. La mezcla de otras aplicaciones y el hardware tienen sus propios niveles y requieren validación física.

## Seguridad y validación física

El arranque nunca abre flujos. Para una prueba autorizada, inicia con `--validate-duplication` y pulsa **Iniciar duplicación** al terminar la selección. Los destinos se eligen con el motor detenido. La desconexión deja el error visible y la reconexión exige un inicio manual. Usa salidas físicas independientes, ya que las rutas virtuales externas o una entrada monitorizada pueden crear realimentación fuera del control de AudioControl.

La copia sólo se procesa en memoria volátil. El render usa `NoPersist`. La duplicación carece de acceso a micrófonos, telemetría y red, y no escribe roles ni niveles de dispositivos. Se aplican las restricciones de captura del contenido protegido de Windows. [Límites de WASAPI loopback](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) · [Banderas de sesión](https://learn.microsoft.com/windows/win32/coreaudio/audclnt-sessionflags-xxx-constants)

El propietario confirmó las seis comprobaciones mínimas de 3A. Las pruebas exhaustivas de 3A y la validación física de 3B y 3C se agrupan en el [registro físico de 3G](BLOCK_3_VALIDATION.md).

## Verificación automatizada

La restauración bloqueada y Release finalizaron con 0 errores y 0 advertencias. Pasaron 254 pruebas, sin fallos ni omisiones. Las pruebas ejecutan el motor con PCM sintético y adaptadores simulados. Se conserva la cobertura del motor multidispositivo. En 3C se comprueban además los niveles, silencios combinados, rampas, cambios concurrentes, saturación, formatos, aislamiento del material de origen, controles WPF y cambios durante preparación, parada y desconexión.

Para repetir la medición por número de destinos tras compilar Release:

```powershell
$env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST = '1'
foreach ($count in @(1, 4)) {
    dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~RepeatedCyclesAndOptionalSyntheticMeasurement&DisplayName~count: $count" --logger 'console;verbosity=detailed'
}
Remove-Item Env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST

$env:AUDIOCONTROL_STRESS_DUPLICATION_TEST = '1'
dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter 'FullyQualifiedName~FrequentGainAndMuteChangesKeepFourBuffersBounded' --logger 'console;verbosity=detailed'
Remove-Item Env:AUDIOCONTROL_STRESS_DUPLICATION_TEST
```

## Rendimiento simulado de 3B

Una instancia nueva del proceso de pruebas por fila. Se hicieron 20 ciclos de inicio y parada por configuración y luego se midió una copia activa durante 10 segundos, tras 12 segundos de estabilización. La señal y los adaptadores son simulados. RAM, CPU, hilos y manejadores corresponden al proceso de pruebas completo.

| Destinos | RAM residente | Memoria privada | CPU | Hilos | Manejadores activos | Capacidad total en cuadros | Desbordamientos / descartes |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 82,62 MiB | 37,37 MiB | 93,75 ms | 23 | 392 | 9.600 | 0 / 0 |
| 2 | 83,07 MiB | 37,60 MiB | 62,50 ms | 24 | 397 | 19.200 | 0 / 0 |
| 3 | 83,18 MiB | 37,93 MiB | 93,75 ms | 24–25 | 402 | 28.800 | 0 / 0 |
| 4 | 82,84 MiB | 37,43 MiB | 140,62 ms | 25–26 | 407–408 | 38.400 | 0 / 0 |

La primera ejecución conjunta acumuló manejadores entre escenarios y motivó la repetición en procesos separados. Tras recolección administrada, los procesos separados registraron 372–374 manejadores antes de los ciclos, 381–383 después de 20 ciclos y 380–383 al cerrar el último ensayo. Los adaptadores confirmaron una liberación por flujo en cada ciclo. Las muestras muestran el calentamiento inicial del proceso de pruebas y no certifican la liberación de recursos nativos durante una sesión prolongada.

La referencia de 3A con un destino fue de 80,72 MiB residentes, 36,44 MiB privados, 78,12 ms de CPU y 391 manejadores. El coste adicional de un único destino es pequeño en estas muestras y cada salida añade un trabajador y su cola. Los tiempos de CPU pueden variar por planificación. La prueba de destino lento provocó desbordamientos aislados de forma deliberada por separado de esta medición.

## Rendimiento simulado de 3C

Se siguió el procedimiento de 3B con un proceso nuevo por fila, 20 ciclos de inicio y parada, 12 segundos de estabilización y 10 segundos de muestreo. El ajuste durante el muestreo fue el inicial, 100 % general y 10 % por copia. La memoria y la CPU corresponden al proceso de pruebas, incluido el host y los adaptadores simulados.

| Fase y destinos | RAM residente | Memoria privada | CPU | Hilos | Manejadores | Cuadros en cola / capacidad | Desbordamientos / descartes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 3B, 1 destino | 82,62 MiB | 37,37 MiB | 93,75 ms | 23 | 392 | — / 9.600 | 0 / 0 |
| 3C, 1 destino | 85,59 MiB | 40,10 MiB | 78,12 ms | 23 | 392 | 480–720 / 9.600 | 0 / 0 |
| 3B, 4 destinos | 82,84 MiB | 37,43 MiB | 140,62 ms | 25–26 | 407–408 | — / 38.400 | 0 / 0 |
| 3C, 4 destinos | 85,76 MiB | 39,97 MiB | 140,62 ms | 26 | 405–407 | 2.640–3.360 / 38.400 | 0 / 0 |

Las muestras de 3C registraron alrededor de 3 MiB adicionales en el conjunto residente del host y los mismos límites de PCM. Sirven para detectar cambios grandes del escenario simulado. La cuantización de CPU, el planificador y el propio proceso de pruebas influyen en las cifras. En ambos escenarios de 3C el recuento después de la recolección fue 374 manejadores antes de los ciclos, 383 tras los 20 ciclos y 383 al terminar el ensayo.

El ensayo prolongado ejecutó **6.001 rondas** de cambios de volumen y silencio en cuatro destinos durante **120,01 s**. La ocupación total máxima observada fue de **4.080 / 38.400 cuadros**, con **0 desbordamientos y 0 descartes**. El proceso acumuló **1.437,50 ms** de CPU, pasó de **42,52 a 41,89 MiB** privados y de **412 a 420 manejadores** durante el ensayo. Se verificó que cada copia alcanzó el último nivel solicitado y que cada flujo simulado se liberó al parar. La evaluación prolongada de recursos nativos y dispositivos reales queda en 3G.

## Referencia histórica de 3A

Se estabilizó cada pantalla durante 12 segundos y se midió algo más de 10 segundos. Inicio, Mezclador y Duplicación detenida se visitaron en ese orden en la misma instancia en modo ordinario. Se observó señal preexistente en los medidores antes y después de Mezclador, sin modificarla. El motor activo simulado se midió por separado en el proceso de pruebas, que incluye el host y los adaptadores simulados.

| Escenario | RAM residente media | Memoria privada media | CPU | Hilos | Manejadores |
| --- | ---: | ---: | ---: | ---: | ---: |
| Inicio | 151,85 MiB | 115,35 MiB | 0 ms | 21–25 | 675–681 |
| Mezclador con señal preexistente | 175,56 MiB | 134,89 MiB | 328,12 ms | 25 | 700 |
| Duplicación detenida | 189,41 MiB | 147,23 MiB | 0 ms | 17–21 | 687–696 |
| Motor activo simulado en el proceso de pruebas | 80,72 MiB | 36,44 MiB | 78,12 ms | 21–22 | 391 |

La muestra de referencia de 2C.3 registró 168,78 MiB residentes, 131,58 MiB privados y 0 ms de CPU en Inicio. En Mezclador con señal registró 199,21 MiB residentes, 155,66 MiB privados y 140,6 ms de CPU. En esta ejecución se observó menos memoria y más CPU de Mezclador con señal. Las muestras de señal y la carga del equipo no se controlaron. La medición de Duplicación detenida abarca la aplicación completa y conserva el historial de navegación de esa instancia. Sigue pendiente medir un Mezclador sin actividad sonora confirmada y medir la copia real, su coste sostenido y la liberación de recursos nativos. El cierre ordinario observado tardó 164 ms.

## Captura por aplicación en 3E

El adaptador Process Loopback y la captura de endpoint entregan PCM al mismo motor. El árbol se fija por PID verificado y el origen termina si el proceso se cierra o pierde identidad. El monitor de sesiones detecta coincidencias conocidas entre el original y un destino. [Flujo y límites por aplicación](APPLICATION_AUDIO_DUPLICATION.md)

## Trabajo posterior

3D ajusta el paso del conversor con estimación de relojes y ocupación. La rampa conserva su base en cuadros de salida. La latencia acústica requiere una comprobación separada en hardware. [Sincronización experimental](AUDIO_SYNCHRONIZATION.md)

## Recuperación en 3F

La interfaz distingue preparar, ejecutar, funcionar parcialmente, detener, error recuperable y detención pendiente. Los plazos de preparación y parada cancelan el trabajo y mantienen la exclusión hasta la liberación. Una reconexión, un cambio de predeterminado o una reanudación sólo actualizan el estado y la disponibilidad. El siguiente inicio requiere selección válida y una orden manual. [Recuperación y supervisión](AUDIO_RESILIENCE.md)
