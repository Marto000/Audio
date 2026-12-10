# Motor experimental de duplicación 3A

AudioControl puede copiar en memoria la mezcla completa de una salida de reproducción a una segunda salida distinta. El flujo original conserva su ruta. La implementación requiere Windows y dos endpoints render activos con formatos admitidos. La sección **Duplicación** está presente en el arranque ordinario con la captura deshabilitada. El argumento `--validate-duplication` permite iniciar manualmente una prueba física después de la autorización del propietario.

## Arquitectura y flujo de datos

```mermaid
flowchart LR
    A["Salida de origen activa"] --> B["Captura WASAPI Loopback compartida"]
    B --> C["Conversión PCM y ganancia 0,10"]
    C --> D["Búfer circular de hasta 200 ms"]
    D --> E["Render WASAPI compartido"]
    E --> F["Salida secundaria activa"]
```

- **Core** expone `IAudioDuplication`, el par de endpoints, el estado, los errores, las métricas y los formatos. Sus tipos son independientes de Windows.
- **Audio** separa `DuplicationEngine` de `WindowsDuplicationBackend` y de `DuplicationPcmBuffer`. El motor acepta un adaptador simulado para las pruebas. El adaptador nativo utiliza los contratos públicos de `IMMDevice`, `IAudioClient`, `IAudioCaptureClient` y `IAudioRenderClient`. Reutiliza las enumeraciones de NAudio 2.2.1 y conserva el puntero exacto de `GetMixFormat` de cada salida al inicializar su flujo. La apertura compartida con este formato es la comprobación efectiva que hace el motor de Windows.
- **App** reutiliza la instantánea del monitor de dispositivos y mantiene selección, comandos y textos en `DuplicationViewModel`. El Dispatcher recibe instantáneas de estado y métricas a 4 Hz mientras el motor está activo. El trabajador es dueño de las referencias COM, las muestras y el procesamiento PCM.

El backend valida ambos IDs con MMDevice y vuelve a comprobar estado activo y dirección render antes de arrancar. La comparación de IDs usa igualdad ordinal sin distinción de mayúsculas y verifica la identidad devuelta por Windows. Un mutex local limita las instancias de AudioControl en la sesión de Windows a un único par de salidas en funcionamiento. El módulo vive separado del enrutamiento privado y de las operaciones de volumen, silencio y roles. [Captura loopback de endpoint](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) · [Inicialización de WASAPI](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize) · [Formato de mezcla](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getmixformat)

## Formatos

| Aspecto | Formato admitido en captura y reproducción |
| --- | --- |
| Frecuencia | 44,1 o 48 kHz. Conversión nominal con interpolación lineal y fase entera entre paquetes. |
| Canales | Mono o estéreo. Mono se replica en L/R. Estéreo a mono usa la media de L/R. |
| PCM entero | Little endian, con signo de 16, 24 o 32 bits. Se acepta además PCM de 24 bits válidos alineados a la izquierda en un contenedor de 32 bits. |
| IEEE Float | 32 bits. Las muestras no finitas se tratan como cero y los valores finitos se limitan antes de aplicar la ganancia. |
| WAVEFORMATEXTENSIBLE | Subtipo PCM o IEEE Float. Máscara sin especificar, canal central mono o L/R estéreo. Se comprueban los bits válidos y la alineación de trama. |

El formato de mezcla de cualquiera de las salidas puede impedir el inicio. En particular, 96 kHz, multicanal, máscaras distintas, codificación comprimida y passthrough quedan fuera del soporte de 3A. La interpolación lineal no incluye un filtro antialias dedicado. La validación física evaluará artefactos y continuidad. El motor pide un búfer nativo de 40 ms por flujo y usa la capacidad real informada por WASAPI. [WAVEFORMATEXTENSIBLE](https://learn.microsoft.com/windows-hardware/drivers/ddi/ksmedia/ns-ksmedia-waveformatextensible) · [IAudioCaptureClient::GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer)

## Búfer, métricas y ciclo de vida

- La cola circular está acotada a 200 ms en el formato de destino, con un máximo de 9.600 cuadros o 75 KiB de PCM flotante estéreo. Los dos bloques temporales se reservan al inicio y cada capacidad nativa debe caber en un segundo de su formato. La ruta de conversión no asigna por muestra ni por paquete.
- El render se prepara con silencio. La cola reúne 20 ms de cuadros antes de emitir muestras de la copia y vuelve a hacerlo después de una falta de muestras. El trabajador intenta procesar paquetes cada 5 ms, condicionado por el planificador. Cuando faltan datos genera silencio y, si la cola se llena, descarta los cuadros más antiguos. Una discontinuidad de captura vacía la cola y reinicia la interpolación.
- Las métricas miden cuadros en cola, capacidad, eventos de desbordamiento y falta de muestras, cuadros descartados, cuadros de silencio añadidos, tiempo y errores de ambos flujos. El comienzo en silencio y una fuente pausada pueden incrementar las faltas. La ocupación describe la cola interna. La latencia acústica incluye también Windows, controladores, DSP y cada dispositivo.
- **Detenido → Preparando → En funcionamiento → Deteniendo → Detenido** es el recorrido normal. Al perder una salida o fallar un flujo, el trabajador libera los servicios, clientes, endpoints, enumerador y mutex antes de publicar el estado final. La comprobación de endpoints se repite aproximadamente cada 250 ms y una invalidación WASAPI puede detectarse antes. La cancelación de inicio y el cierre de ventana esperan el desmontaje. La reconexión permite un nuevo inicio manual.
- La ganancia aplicada sólo a la copia es **0,10 en amplitud**, equivalente a **−20 dB**. Los niveles efectivos dependen también del dispositivo y de la ganancia externa. Usa un nivel físico bajo al validar la copia.

## Seguridad y recuperación

El arranque nunca abre flujos. El módulo sólo acepta endpoints de reproducción, descarta pares con la misma identidad y no permite crear cadenas internas. Un grafo de audio externo, un dispositivo virtual configurado por otra aplicación o el retorno acústico a una entrada monitorizada pueden crear rutas fuera de la vista del motor. Elige dos salidas físicas independientes para el ensayo inicial.

La copia sólo se procesa en memoria volátil. No hay ficheros, transmisión, telemetría ni volcado de PCM. El render usa `NoPersist` y este motor no escribe dispositivos predeterminados, volumen, silencio ni políticas. El loopback comparte las restricciones de captura del contenido protegido y se puede observar silencio o un error. [Límites de WASAPI loopback](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) · [Banderas de sesión](https://learn.microsoft.com/windows/win32/coreaudio/audclnt-sessionflags-xxx-constants)

Si aparece distorsión, un eco inesperado o una pérdida de dispositivo, pulsa **Detener duplicación** y comprueba la salida original. Si es necesario, cierra AudioControl. Confirma los dos formatos y el estado de las salidas en Configuración de Windows. La reconexión deja el motor detenido con el último error visible hasta que se solicite un nuevo inicio. Para volver al modo ordinario, inicia la aplicación sin el argumento de validación.

## Procedimiento físico para 3G

El propietario confirmó seis comprobaciones físicas mínimas. Las pruebas exhaustivas, incluida la sesión de 30 minutos, se trasladaron a 3G. El [registro del bloque 3](BLOCK_3_VALIDATION.md) indica cuáles siguen pendientes. Ejecutar sólo tras autorización del propietario. Usar una señal local conocida y de bajo nivel, con permiso para duplicarla. Probar primero **LG ULTRAGEAR+** como salida de origen y **CORSAIR VIRTUOSO XT** como salida secundaria. Si un perfil, formato o ruta compartida impide una primera medición fiable, usar dos endpoints cableados independientes, por ejemplo una salida HDMI estéreo y un DAC USB estéreo, a 48 kHz al inicio.

1. Anotar la salida general, la salida de la aplicación de prueba, el volumen y silencio de ambos endpoints y sus formatos. Confirmar que la señal suena por LG ULTRAGEAR+ antes de abrir AudioControl. En el arranque ordinario, verificar que **Iniciar duplicación** permanece deshabilitado y que la secundaria sigue sin recibir la copia.
2. Cerrar la instancia ordinaria. Iniciar con `--validate-duplication` y comprobar que el motor sigue detenido hasta pulsar el botón. Probar que elegir el origen también como destino bloquea el inicio. Seleccionar CORSAIR VIRTUOSO XT y pulsar **Iniciar duplicación** una vez.
3. Confirmar el original audible por LG y la copia simultánea por CORSAIR. Verificar nivel inicial seguro, ausencia de realimentación, controles generales intactos y nivel original estable. Pausar y reanudar la fuente, comprobar silencio y continuidad. Pulsar **Detener duplicación** y verificar que sólo cesa la copia.
4. Probar por separado la desconexión de la secundaria y del origen. Confirmar el error correspondiente, la parada y la ausencia de reanudación tras reconectar. Seleccionar de nuevo el par y reiniciar manualmente. Cerrar con el motor activo y comprobar la salida del proceso y el cese de la copia.
5. Con el motor detenido, probar un par de formatos 44,1/48 kHz y un formato incompatible disponible. Verificar el mensaje de rechazo. Restablecer los valores de formato que el propietario haya cambiado para el ensayo.
6. Ejecutar al menos 30 minutos con los dos endpoints cableados y recoger cada cinco minutos CPU, RAM, hilos, manejadores y métricas de la cola. Escuchar cortes y retardo perceptible y distinguirlo de los cuadros en búfer. Repetir varios ciclos y confirmar **Inicio**, **Mezclador** y **Configuración**. Restituir la configuración y niveles originales del equipo.

## Verificación automatizada

La restauración bloqueada y Release terminaron con 0 errores y 0 advertencias. Las 216 pruebas se completaron sin fallos ni omisiones. Se usaron dos flujos simulados y PCM sintético. El ensayo prolongado de la cola procesó el equivalente a 300 segundos de entrada con un consumidor deliberadamente más lento, sin aumentar la capacidad ni asignar memoria administrada en el bucle de conversión. Otro ensayo hizo 40 ciclos de inicio y parada y comprobó una liberación por flujo.

Para repetir la medición adicional de 12 segundos de estabilización y 10 segundos de muestreo en el proceso de pruebas, ejecuta después de compilar Release:

```powershell
$env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST = '1'
dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter RepeatedCyclesReleaseWorkersAndPermitFreshStarts --logger 'console;verbosity=detailed'
Remove-Item Env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST
```

La muestra del motor activo simulado terminó con 720 de 9.600 cuadros en cola, 4 faltas durante el arranque, 960 cuadros de silencio, 0 desbordamientos y 0 descartes. Los relojes del ensayo sintético comparten el trabajador. Siguen pendientes la medición prolongada con relojes reales y la comprobación de liberación de recursos nativos bajo carga.

## Rendimiento observado

Se estabilizó cada pantalla durante 12 segundos y se midió algo más de 10 segundos. Inicio, Mezclador y Duplicación detenida se visitaron en ese orden en la misma instancia en modo ordinario. Se observó señal preexistente en los medidores antes y después de Mezclador, sin modificarla. El motor activo simulado se midió por separado en el proceso de pruebas, que incluye el host y los adaptadores simulados.

| Escenario | RAM residente media | Memoria privada media | CPU | Hilos | Manejadores |
| --- | ---: | ---: | ---: | ---: | ---: |
| Inicio | 151,85 MiB | 115,35 MiB | 0 ms | 21–25 | 675–681 |
| Mezclador con señal preexistente | 175,56 MiB | 134,89 MiB | 328,12 ms | 25 | 700 |
| Duplicación detenida | 189,41 MiB | 147,23 MiB | 0 ms | 17–21 | 687–696 |
| Motor activo simulado en el proceso de pruebas | 80,72 MiB | 36,44 MiB | 78,12 ms | 21–22 | 391 |

La muestra de referencia de 2C.3 registró 168,78 MiB residentes, 131,58 MiB privados y 0 ms de CPU en Inicio. En Mezclador con señal registró 199,21 MiB residentes, 155,66 MiB privados y 140,6 ms de CPU. En esta ejecución se observó menos memoria y más CPU de Mezclador con señal. Las muestras de señal y la carga del equipo no se controlaron. La medición de Duplicación detenida abarca la aplicación completa y conserva el historial de navegación de esa instancia. Sigue pendiente medir un Mezclador sin actividad sonora confirmada y medir la copia real, su coste sostenido y la liberación de recursos nativos. El cierre ordinario observado tardó 164 ms.

## Limitaciones de 3A

Validar con hardware el ABI público, el arranque y cierre, los formatos reales del par previsto y la estabilidad bajo carga. La comprobación física de discontinuidades y latencia perceptible queda en 3G. Una eventual ampliación requiere aislar el fallo y presupuesto de búfer de cada salida secundaria. La corrección adaptativa de deriva corresponde a 3D. 3A sólo convierte la frecuencia nominal, así que los relojes independientes pueden generar faltas y descartes durante una ejecución prolongada.
