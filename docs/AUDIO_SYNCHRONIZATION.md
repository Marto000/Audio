# Sincronización experimental de Duplicación (3D y 9B)

Una captura loopback alimenta hasta cuatro trabajadores de reproducción. Cada destino conserva su mezcla PCM, ganancia, reloj de salida y cola. **Equilibrado**, compensación activada y 0 ms de retardo adicional son los ajustes iniciales. El motor fija la configuración al iniciar. Se puede modificar o restablecer con el motor detenido. El original sigue su propia ruta.

## Fuentes de tiempo y contratos públicos

| API | Firma, unidad y uso |
| --- | --- |
| IAudioClock | `HRESULT GetFrequency(UINT64*)` y `HRESULT GetPosition(UINT64*, UINT64*)`. La unidad de posición depende del flujo. Dividir por la frecuencia nominal del mismo servicio produce segundos de flujo. La segunda salida contiene QPC normalizado a unidades de 100 ns. `S_OK` indica lectura utilizable y `S_FALSE` indica precisión reducida. 3D descarta esa muestra y obtiene el servicio en el hilo del render mediante GetService. [Frecuencia](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclock-getfrequency) · [Posición](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclock-getposition) |
| IAudioClock2 | `HRESULT GetDevicePosition(UINT64*, UINT64*)` obtiene cuadros de hardware y QPC en unidades de 100 ns en modo compartido. La frecuencia del hardware puede diferir del formato de mezcla. La posición detenida puede devolver un estado de parada. Se investigó la interfaz. 3D usa el reloj del flujo con frecuencia del propio contrato, para evitar interpretar los cuadros de hardware con una frecuencia de mezcla. [Posición de hardware](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclock2-getdeviceposition) |
| IAudioCaptureClient | `HRESULT GetBuffer(BYTE**, UINT32*, DWORD*, UINT64*, UINT64*)`. Posición del primer cuadro del paquete en cuadros de captura y QPC en 100 ns. Se correlaciona con la frecuencia del formato del flujo. Se descartan marcas con `TIMESTAMP_ERROR`. `DATA_DISCONTINUITY` reinicia la referencia y el procesamiento de cola sin convertir la marca en una posición absoluta. [Paquete de captura](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer) |
| IAudioClient | `HRESULT GetStreamLatency(REFERENCE_TIME*)` entrega un máximo declarado en unidades de 100 ns tras inicializar el flujo. `HRESULT GetCurrentPadding(UINT32*)` entrega cuadros pendientes en render compartido. En captura compartida describe el siguiente paquete disponible. Se presentan ambos como datos distintos. [Latencia de flujo](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getstreamlatency) · [Padding](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getcurrentpadding) |
| QPC | `BOOL QueryPerformanceCounter(LARGE_INTEGER*)` devuelve ticks monotónicos de un origen local común. `QueryPerformanceFrequency` informa ticks por segundo, y el motor usa las equivalentes `Stopwatch.GetTimestamp()` y `Stopwatch.Frequency` de .NET. Los ticks se expresan en unidades de 100 ns para contrastar las marcas WASAPI. Esa unidad no implica que el controlador muestree o entregue datos con esa precisión. [Marcas de alta resolución](https://learn.microsoft.com/windows/win32/sysinfo/acquiring-high-resolution-time-stamps) · [Firma de QPC](https://learn.microsoft.com/windows/win32/api/profileapi/nf-profileapi-queryperformancecounter) |

El ABI se contrastó con `Audioclient.h` del SDK público. Se reutilizan las interfaces y los tipos de la solución. El servicio IAudioClock se libera en el mismo trabajador que lo abre. No hay interfaces privadas nuevas. [Cabecera pública](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/um/Audioclient.h)

## Arquitectura temporal

- **Procesamiento PCM.** Tiempo observado de conversión de un paquete y preparación del último bloque de salida. Se excluyen espera en cola, llamadas al controlador y reproducción.
- **Búferes.** La cola PCM administrada se expresa en cuadros y también en milisegundos a la frecuencia nominal del destino. El padding WASAPI es una segunda cola.
- **Reproducción en cola estimada.** Suma de ambas colas muestreadas, cuando la salida está prellenada y WASAPI informa padding. Es una aproximación del tiempo pendiente de la ruta digital de un cuadro nuevo. El máximo de flujo declarado se muestra aparte, para evitar contarlo de nuevo.
- **Latencia acústica.** Tiempo físico de origen a salida audible, incluidos DSP, transporte y hardware. Requiere una medición externa con una referencia común.
- **Diferencia entre relojes.** Diferencia de velocidad estimada a partir de las pendientes respecto de QPC. **Deriva acumulada** es el desplazamiento que esa diferencia produciría con el tiempo. Por ejemplo, 250 ppm sostenidos equivalen aproximadamente a 15 ms por minuto.
- **Desfase entre dispositivos.** Diferencia de instantes de reproducción para la misma referencia de señal. Las posiciones absolutas WASAPI tienen orígenes diferentes y no etiquetan el mismo cuadro después de introducir silencio o remuestrear. 3D permite añadir retraso de un lado y estabiliza el ritmo. Medir el desfase acústico entre copias o con el original requiere una referencia de señal.
- **Jitter.** Variación temporal de las observaciones o llegadas de paquetes. El indicador calcula un residuo suavizado de los intervalos posición/QPC. Puede incluir granularidad del reloj o del controlador.

El estimador por dispositivo conserva posición, frecuencia, QPC, frecuencia efectiva y confianza. En intervalos de al menos 4 s estima `r = (Δposición/f_nominal) / Δt_QPC`. La frecuencia efectiva es `f_PCM × r` y la deriva es `(r−1) × 10⁶` ppm. La actualización de la deriva aplica un peso de 0,25 a la medición nueva. Una regresión de posición o QPC, cambio de frecuencia nominal, salto residual de más de 50 ms o jitter suavizado de más de 12 ms invalida el ancla. Se exige progreso reciente en 1,25 s. Se descartan marcas que disten más de 3 s de la observación local. Tras una anomalía se adquieren nuevas referencias. La falta de un par fiable activa el control por ocupación.

## Viabilidad de calibración automática en 9B

Con los relojes de flujo y el contador común se puede estimar la diferencia de ritmo sin añadir hardware. El controlador corrige esa deriva. Las lecturas de padding permiten seguir la cola digital. El máximo de flujo permanece fijo durante la sesión. El [loopback de WASAPI](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) puede proceder del motor de audio o de un punto de captura del hardware. Ninguna de esas referencias permite observar de forma general la llegada del sonido al oyente tras el transporte, el DSP y la propagación.

Un micrófono integrado podría servir como referencia común para comparar pulsos separados de varios altavoces mediante correlación en una posición fija. Requeriría captura autorizada, señal distinguible y ensayos repetibles de ruido, ecos, procesamiento del micrófono y geometría. No cubre auriculares aislados ni permite deducir la latencia absoluta sin conocer el recorrido de entrada. Se mantiene la compensación de ritmo y el ajuste manual. No se emiten tonos ni se activa el micrófono para calibrar.

## Controlador y remuestreo

El error es `objetivo_del_perfil − (cola_ms − retardo_manual_ms)`. Un filtro de primer orden con escala temporal de 1,5 s reduce la influencia de paquetes e hilos. Cada 250 ms, el PI combina `Kp × error` y la integral acotada. Si los dos relojes son fiables, añade `((r_destino / r_origen) − 1) × 10⁶` ppm. Un valor positivo produce más cuadros por paquete. La integral sólo avanza dentro del margen o en sentido de salida de la saturación.

Desde 9B, al perder el reloj se transfiere su última aportación a la integral acotada. Al recuperarlo se descuenta la parte ya aprendida en el mismo sentido. El exceso de jitter invalida la lectura en la propia actualización, sin esperar al cierre de la ventana de cuatro segundos.

La corrección se limita a **±1.250 ppm** y su cambio a **200 ppm/s**. El ensayo inicial de ±1.000 ppm podía igualar un desfase de velocidad de 1.000 ppm sin margen para corregir el error acumulado al arrancar. Se añadieron 250 ppm de margen y se verificó la convergencia hasta ±1.000 ppm. Los casos de ±1.750 ppm saturan y pueden necesitar las protecciones de emergencia. La interfaz muestra el estado al límite. Durante el prellenado se suspende la integración y una discontinuidad de captura vacía la cola afectada y reinicia fase, controlador y referencias.

La relación de remuestreo es `f_dst/f_src × (1 + u × 10⁻⁶)`. La fase de la interpolación se conserva en enteros de punto fijo de escala 10⁶. Un ajuste cambia el paso de salida y conserva la fase acumulada. La rampa de ganancia de 10 ms sigue contando cuadros de salida. El procesado utiliza los mismos bloques temporales y no asigna memoria por muestra. Sólo la emergencia trunca la cola al llenarse o introduce silencio ante falta de cuadros.

La interpolación lineal mantiene continuidad de fase y amplitud, y su respuesta atenúa altas frecuencias. Al convertir de 48 a 44,1 kHz, señales cercanas a Nyquist pueden plegarse al bajar la frecuencia. Se conserva el conversor lineal de esta fase y se deja el antialias dedicado pendiente de una medición espectral y física. Un FIR polifásico sería una opción sin paquetes externos, con mayor coste, estado y retardo de grupo. La compensación pequeña de deriva no elimina esta limitación.

## Perfiles y memoria

| Perfil | Objetivo administrado sin retardo | Kp, ppm/ms | Ki, ppm/(ms·s) | Margen hasta 200 ms |
| --- | ---: | ---: | ---: | ---: |
| Baja latencia | 25 ms | 85 | 2,0 | 175 ms |
| Equilibrado | 45 ms | 70 | 1,5 | 155 ms |
| Estable | 65 ms | 50 | 0,9 | 135 ms |

El modo bajo acumula menos antes de reproducir y corrige con más decisión. Estable deja más margen frente a faltas y ajusta más lentamente. En un ensayo PCM con la cola inicialmente en su objetivo, una interrupción de captura de 35 ms generó 10 ms de silencio en Baja latencia y cero en los otros perfiles. Con 55 ms, los tres resultados fueron 30, 10 y 0 ms de silencio. El retardo manual de **0–150 ms** extiende en la misma cantidad tanto el prellenado como la capacidad de esa cola. En el cálculo del PI se resta esa aportación manual para conservar el objetivo propio del perfil. El objetivo combinado máximo es 215 ms y la capacidad máxima es 350 ms por destino. Todos los retardos son añadidos.

Con cuatro destinos estéreo a 48 kHz y retardo máximo se reservan hasta **4 × 16.800 cuadros × 8 bytes = 537.600 bytes** de colas. Desde 9A los bloques de render suman como máximo otros 537.600 bytes. Con hasta 384.000 bytes para la captura, el techo del PCM administrado pasa de **2.457.600 a 1.459.200 bytes** con retardo máximo y de **2.227.200 a 998.400 bytes** con retardo cero. Son límites calculados para los formatos admitidos. Los búferes nativos de Windows, las pilas y las estructuras de control se contabilizan aparte.

### Faltas y recuperación en 9B

El prellenado espera al menos el objetivo redondeado hacia arriba y un bloque completo de salida. Los paquetes marcados como silenciosos contienen cuadros válidos. El silencio inicial no incrementa faltas ni cuadros ausentes. Si una copia ya iniciada agota su cola, se cuenta una falta y los cuadros que se completan con silencio hasta recuperar el prellenado. Una discontinuidad de captura se registra por separado y descarta los cuadros pendientes. Las cifras antiguas de silencio de 3D a 3F incluían el prellenado.

Si un bloque queda incompleto, se atenúan hasta 2 ms de las últimas muestras disponibles. Si ya no quedan muestras, no se puede suavizar la salida anterior. Al volver tras falta, discontinuidad o desbordamiento se aplica una entrada de 10 ms hasta el objetivo vigente, respetando el silencio. La corrección de deriva conserva la fase de remuestreo entre paquetes.

## Simulaciones y criterios de aceptación

Release y la restauración bloqueada terminaron con cero errores y advertencias. Pasaron 287 pruebas sin fallos ni omisiones. Se usan dos comprobaciones complementarias. Una procesa PCM real de prueba y verifica continuidad de fase en las dos conversiones de formato, volumen y silencio. La otra acelera la dinámica de colas conservando cuadros fraccionarios, el PI de producción y los estimadores de reloj. Ejecuta un paso de 250 ms virtuales y añade jitter reproducible de paquetes y marcas. Las simulaciones de 30 minutos, 2 horas y 8 horas corresponden a **tiempo simulado**, sin dispositivos de audio.

- Hasta ±1.000 ppm con relojes disponibles, los casos requieren cero cuadros descartados y de silencio en el modelo, error de deriva ≤30 ppm, rango de ocupación estacionaria ≤4 ms y convergencia antes de 180 s. Se define convergencia como diez segundos dentro de ±5 ms del objetivo y ±100 ppm del ritmo requerido.
- En modo degradado, se exige la misma continuidad de cola para ±500 y ±1.000 ppm, corrección dentro de 45 ppm del ritmo y convergencia antes de 240 s.
- A ±1.750 ppm se verifica saturación en 1.250 ppm y ocupación acotada aunque actúe la protección. También se ensayan relojes congelados, regresiones, cambios de frecuencia, jitter y nuevas referencias tras discontinuidad.

Para cuatro destinos modelados, los casos fueron −1.000 ppm en Baja latencia, −100 en Equilibrado, +250 en Equilibrado con 150 ms adicionales y +1.000 en Estable.

| Duración virtual | Con compensación, descartes / silencio | Sin compensación, descartes / silencio |
| --- | ---: | ---: |
| 30 min | 0 / 0 | 79.260 / 95.559 |
| 2 h | 0 / 0 | 364.399 / 419.518 |
| 8 h | 0 / 0 | 1.504.868 / 1.715.528 |

En 8 h, los rangos estacionarios de cola fueron 24,0–26,0, 44,0–46,0, 194,0–195,9 y 64,1–65,9 ms. La convergencia de esos cuatro casos fue de 33,5, 3,0, 5,0 y 40,2 s. El modelo contabiliza cuadros fraccionarios redondeados al final. No reproduce el comportamiento de un controlador, el planificador ni los relojes de un dispositivo físico.

```powershell
dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~DuplicationSynchronizationTests --logger 'console;verbosity=detailed'

$env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST = '1'
foreach ($count in @(1, 4)) {
    dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~RepeatedCyclesAndOptionalSyntheticMeasurement&DisplayName~count: $count" --logger 'console;verbosity=detailed'
}
Remove-Item Env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST
```

## Rendimiento del motor simulado

Se reutilizó el procedimiento de 3C con un proceso de pruebas separado por caso. Los dispositivos fueron simulados con relojes nominalmente iguales en 3D. Las mediciones siguieron 20 ciclos de inicio y parada, 12 s de estabilización y 10 s de muestreo. Los valores del proceso incluyen el entorno de pruebas.

| Fase y destinos | RAM residente | Memoria privada | CPU | Hilos | Manejadores | Cuadros en cola, mín. / media / máx. |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 3C · 1 | 85,59 MiB | 40,10 MiB | 78,12 ms | 23 | 392 | 480 / — / 720 |
| 3D · 1 | 88,37 MiB | 42,85 MiB | 203,12 ms | 22–23 | 392 | 1.930 / 2.065 / 2.179 |
| 3C · 4 | 85,76 MiB | 39,97 MiB | 140,62 ms | 26 | 405–407 | 2.640 / — / 3.360 |
| 3D · 4 | 88,61 MiB | 43,32 MiB | 78,12 ms | 25–26 | 407 | 7.924 / 8.224 / 8.590 |

3D registró cero desbordamientos y descartes y contabilizó **2.400** y **8.640** cuadros de silencio acumulados desde el inicio para uno y cuatro destinos. El contador incluye el prellenado. Las estimaciones de deriva medidas estuvieron entre **1,0 y 1,7 ppm**. La corrección leída al final fue **112,4 ppm** con un destino y entre **101,8 y 277,8 ppm** con cuatro. Los relojes del adaptador simulado avanzan con el tiempo monotónico y la cadencia efectiva de entrega depende del planificador. La diferencia entre ambas medidas incluye el ajuste por ocupación. Los tiempos de convergencia anteriores pertenecen al modelo determinista.

El objetivo administrado de Equilibrado es mayor que el prellenado de 3C y explica el aumento de cuadros en cola. El máximo PCM con retardo cero se conserva. La RAM y CPU del proceso de pruebas incluyen el host, hilos y planificación y varían entre muestras. La CPU con un solo destino aumentó 125 ms en 10 s en esta muestra. Con cuatro destinos disminuyó. Hace falta la prueba física sostenida para aislar el coste del controlador y de WASAPI.

## Validación física mínima

El propietario confirmó las 18 comprobaciones mínimas. El registro recoge su observación auditiva y funcional. Para repetir el ensayo tras autorización del propietario, usar dos salidas cableadas independientes, contenido de nivel bajo y el ajuste seguro del 10 %. Iniciar AudioControl con `--validate-duplication`, seleccionar origen y secundario, e iniciar manualmente.

1. Elegir **Equilibrado**, retardo manual de 0 ms y compensación desactivada. Abrir **Sincronización** y anotar estado de ambos relojes, cola, deriva, discontinuidades y percepción inicial. Observar unos minutos con la misma señal y endpoints.
2. Detener, activar la compensación y repetir el mismo intervalo. Comparar ocupación y corrección en régimen estable. Una lectura de reloj no fiable puede mostrar ajuste por ocupación. Anotar pérdidas de cuadros, distorsión grave y cualquier crecimiento evidente de desfase.
3. Detener y añadir un retardo de 50 ms a la copia. Reiniciar manualmente. Usar pulsos o transitorios separados para comprobar que la copia se retrasa de forma perceptible. Restablecer los ajustes al finalizar.
4. Escuchar sirve como observación subjetiva. Para obtener latencia acústica objetiva, medir externamente el mismo transitorio con una referencia temporal común y comparar posiciones de señal. Una prueba auditiva corta o la lectura de la cola sólo orientan.

Las pruebas prolongadas, la medición acústica instrumental y la batería multidispositivo se mantienen en [3G](BLOCK_3_VALIDATION.md).

## Recuperación y relojes en 3F

Un nuevo inicio manual vuelve a crear colas, referencias de reloj, prellenado, fase de remuestreo y controladores de deriva. La ausencia de marcas fiables mantiene el control por ocupación. Una invalidación de la fuente cierra todos los caminos. Un fallo de render aísla su propia cola y deja las referencias y la ganancia de las copias sanas en funcionamiento. El monitor de progreso usa el tiempo monotónico del host y sus plazos describen actividad de trabajadores, sin estimar latencia acústica. [Estabilidad y recuperación](AUDIO_RESILIENCE.md)
