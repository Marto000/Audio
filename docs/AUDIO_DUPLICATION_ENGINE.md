# Motor experimental de duplicación

AudioControl copia en memoria la mezcla completa de una salida de reproducción a entre una y cuatro salidas secundarias activas. La reproducción original conserva su ruta. La sección **Duplicación** está presente en el arranque ordinario con la captura deshabilitada. El argumento `--validate-duplication` permite iniciar manualmente una prueba física después de la autorización del propietario.

## Arquitectura

```mermaid
flowchart LR
    A["Salida de origen"] --> B["Una captura WASAPI Loopback"]
    B --> C1["Conversión y búfer 1"] --> D1["Render WASAPI 1"]
    B --> C2["Conversión y búfer 2"] --> D2["Render WASAPI 2"]
    B --> CN["Conversión y búfer hasta 4"] --> DN["Render WASAPI hasta 4"]
```

- **Core** expone la selección, la parada general e individual y una instantánea con estado, formato, error y métricas de cada endpoint. Sus tipos son independientes de Windows.
- **Audio** abre una captura compartida. Su trabajador distribuye cada paquete a la conversión y cola de cada destino. Cada render tiene su propio trabajador, formato y reloj de salida. Los bloqueos de cola son individuales y cubren sólo el trabajo PCM en memoria. Las llamadas nativas de apertura, escritura y cierre se ejecutan fuera de los bloqueos de cola.
- **App** reutiliza la instantánea del monitor de dispositivos. Permite añadir y retirar destinos con el motor detenido y detener cada copia durante la ejecución. El Dispatcher actualiza los estados y las métricas y no procesa PCM.

Los trabajadores adquieren y liberan sus referencias COM en el mismo hilo. El mutex local conserva exclusión entre instancias de AudioControl en la sesión de Windows, también durante el cierre. La enumeración MMDevice verifica identidad canónica, estado activo y dirección render. La selección rechaza IDs repetidos y el origen como destino. La apertura conserva el formato exacto de `GetMixFormat` de cada salida y usa interfaces públicas. [Captura loopback](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) · [IAudioRenderClient](https://learn.microsoft.com/windows/win32/api/audioclient/nn-audioclient-iaudiorenderclient) · [Formato de mezcla](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getmixformat)

## Formatos

| Aspecto | Formato admitido en captura y reproducción |
| --- | --- |
| Frecuencia | 44,1 o 48 kHz. Conversión nominal con interpolación lineal y fase entera entre paquetes. |
| Canales | Mono o estéreo. Mono se replica en L/R. Estéreo a mono usa la media de L/R. |
| PCM entero | Little endian, con signo de 16, 24 o 32 bits. Se acepta además PCM de 24 bits válidos alineados a la izquierda en un contenedor de 32 bits. |
| IEEE Float | 32 bits. Las muestras no finitas se tratan como cero y los valores finitos se limitan antes de aplicar la ganancia. |
| WAVEFORMATEXTENSIBLE | Subtipo PCM o IEEE Float. Máscara sin especificar, canal central mono o L/R estéreo. Se comprueban los bits válidos y la alineación de trama. |

El formato de mezcla de cualquiera de las salidas puede impedir el inicio del origen o únicamente de ese destino. En particular, 96 kHz, multicanal, máscaras distintas, codificación comprimida y passthrough quedan fuera de los formatos admitidos. La interpolación lineal no incluye un filtro antialias dedicado. La validación física evaluará artefactos y continuidad. El motor pide un búfer nativo de 40 ms por flujo y usa la capacidad real informada por WASAPI. [WAVEFORMATEXTENSIBLE](https://learn.microsoft.com/windows-hardware/drivers/ddi/ksmedia/ns-ksmedia-waveformatextensible) · [IAudioCaptureClient::GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer)

## Límites, métricas y ciclo de vida

- Cada cola conserva hasta **200 ms**, como máximo **9.600 cuadros o 75 KiB** en flotante estéreo. Cuatro colas suman **38.400 cuadros y 300 KiB** en ese formato. Los bloques temporales se validan frente a un segundo de su formato. Con un origen y cuatro destinos, el límite de colas y bloques PCM administrados es **2.227.200 bytes**, aproximadamente **2,12 MiB**. Los búferes nativos de Windows, las pilas de hilos y las estructuras de control tienen su propio coste.
- El máximo de cuatro acota la memoria, el número de trabajadores y el coste de convertir cada paquete en el hilo de captura. El límite se gobierna en `DuplicationEngine` y la interfaz lee el límite del contrato. Antes de aumentarlo, volver a calcular el presupuesto de PCM y medir carga, pérdida de cuadros, latencia, recuperación y cierre con el nuevo número de salidas físicas.
- Cada destino reúne 20 ms de cuadros antes de emitir muestras de la copia. Si faltan cuadros, completa con silencio y vuelve a llenar la cola. Si se llena, descarta sus cuadros más antiguos. Una discontinuidad de captura vacía las colas y reinicia sus interpoladores. Todos los destinos conservan la ganancia interna **0,10** en amplitud, equivalente a **−20 dB**.
- Una copia lenta puede acumular faltas o descartes propios. Un fallo de render o desconexión detiene esa copia, muestra su error y mantiene las demás. Si falla el origen o terminan todas las copias, se cierra la captura. La parada general y el cierre de ventana esperan el desmontaje de los trabajadores. Un controlador atascado en una llamada nativa puede retrasar el cierre general.
- Las métricas por salida muestran ocupación y capacidad, faltas, desbordamientos, cuadros descartados, cuadros de silencio añadidos y errores. La vista general muestra el formato del origen, el tiempo y los errores de captura. La ocupación describe la cola interna. El retardo audible incluye también Windows, los controladores y los dispositivos.

## Seguridad y validación física

El arranque nunca abre flujos. Para una prueba autorizada, inicia con `--validate-duplication` y pulsa **Iniciar duplicación** al terminar la selección. Los destinos se eligen con el motor detenido. La desconexión deja el error visible y la reconexión exige un inicio manual. Usa salidas físicas independientes, ya que las rutas virtuales externas o una entrada monitorizada pueden crear realimentación fuera del control de AudioControl.

La copia sólo se procesa en memoria volátil. El render usa `NoPersist`. La duplicación carece de acceso a micrófonos, telemetría y red, y no escribe roles ni niveles de dispositivos. Se aplican las restricciones de captura del contenido protegido de Windows. [Límites de WASAPI loopback](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) · [Banderas de sesión](https://learn.microsoft.com/windows/win32/coreaudio/audclnt-sessionflags-xxx-constants)

El propietario confirmó las seis comprobaciones mínimas de 3A. Las pruebas exhaustivas de 3A y la validación multidispositivo de 3B se agrupan en el [registro físico de 3G](BLOCK_3_VALIDATION.md).

## Verificación automatizada

La restauración bloqueada y la compilación Release terminaron con cero errores y advertencias. Pasaron 231 pruebas sin fallos ni omisiones. Las pruebas ejecutan el motor con PCM sintético y adaptadores simulados. Comprueban una sola captura, hasta cuatro destinos, formatos distintos, conversiones y colas independientes, desbordamiento aislado, captura activa mientras un render queda bloqueado, parada por destino, cancelación, fallos y liberación de recursos.

Para repetir la medición por número de destinos tras compilar Release:

```powershell
$env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST = '1'
foreach ($count in 1..4) {
    dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~RepeatedCyclesAndOptionalSyntheticMeasurement&DisplayName~count: $count" --logger 'console;verbosity=detailed'
}
Remove-Item Env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST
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

## Referencia histórica de 3A

Se estabilizó cada pantalla durante 12 segundos y se midió algo más de 10 segundos. Inicio, Mezclador y Duplicación detenida se visitaron en ese orden en la misma instancia en modo ordinario. Se observó señal preexistente en los medidores antes y después de Mezclador, sin modificarla. El motor activo simulado se midió por separado en el proceso de pruebas, que incluye el host y los adaptadores simulados.

| Escenario | RAM residente media | Memoria privada media | CPU | Hilos | Manejadores |
| --- | ---: | ---: | ---: | ---: | ---: |
| Inicio | 151,85 MiB | 115,35 MiB | 0 ms | 21–25 | 675–681 |
| Mezclador con señal preexistente | 175,56 MiB | 134,89 MiB | 328,12 ms | 25 | 700 |
| Duplicación detenida | 189,41 MiB | 147,23 MiB | 0 ms | 17–21 | 687–696 |
| Motor activo simulado en el proceso de pruebas | 80,72 MiB | 36,44 MiB | 78,12 ms | 21–22 | 391 |

La muestra de referencia de 2C.3 registró 168,78 MiB residentes, 131,58 MiB privados y 0 ms de CPU en Inicio. En Mezclador con señal registró 199,21 MiB residentes, 155,66 MiB privados y 140,6 ms de CPU. En esta ejecución se observó menos memoria y más CPU de Mezclador con señal. Las muestras de señal y la carga del equipo no se controlaron. La medición de Duplicación detenida abarca la aplicación completa y conserva el historial de navegación de esa instancia. Sigue pendiente medir un Mezclador sin actividad sonora confirmada y medir la copia real, su coste sostenido y la liberación de recursos nativos. El cierre ordinario observado tardó 164 ms.

## Trabajo posterior

3C puede incorporar ganancia independiente en el procesamiento de cada destino, conservando el ajuste seguro de arranque y su aplicación sólo a la copia. La interpolación actual convierte frecuencias nominales. La compensación adaptativa de deriva y latencia corresponde a 3D.
