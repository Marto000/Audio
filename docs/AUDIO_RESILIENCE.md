# Estabilidad y recuperación de la duplicación (3F)

El motor experimental exige `--validate-duplication` y una orden manual tanto para empezar como para volver a iniciar. Cada solicitud abre flujos nuevos. Se comprueban los IDs de los endpoints de reproducción, su estado activo, el formato de mezcla y, en modo aplicación, el PID, la creación, la identidad y las rutas conocidas del árbol. La salida original conserva su enrutamiento y sus niveles.

## Estados y recuperación

| Estado | Qué muestra la interfaz | Acción |
| --- | --- | --- |
| Detenido | Sin sesión activa. Se conserva el último motivo de parada. | Preparar la selección e iniciar manualmente. |
| Preparando | Hay una solicitud en curso y todavía no hay una copia lista. | Esperar o pulsar Detener. |
| En funcionamiento | Hay al menos una copia lista. Las filas distinguen una salida que aún se está preparando. | Ajustar las copias o detenerlas. |
| Funcionamiento parcial | Una o más copias funcionan y alguna salida ha fallado o se ha detenido. | Las copias sanas siguen. Para recuperar un destino, detener la sesión y comprobar la selección. |
| Deteniendo | Se ha solicitado cancelar y aún se están liberando recursos. | Esperar. |
| Error recuperable | El intento falló y terminó su limpieza. | Revisar el origen, los destinos y los niveles. Volver a iniciar manualmente cuando la selección sea válida. |
| Detención pendiente | Un trabajador o un callback superó el plazo. Puede aparecer en una sola fila mientras las demás copias funcionan. | Esperar la liberación. Si persiste, revisar las aplicaciones que usan la salida o reiniciar Windows manualmente. |

El origen y el mutex pertenecen a un trabajador. Cada render pertenece a otro trabajador. Las llamadas COM, incluidas las liberaciones, quedan en sus hilos de trabajo o en el MTA de activación. La parada general cancela los tokens y devuelve la misma tarea de desmontaje a todos sus solicitantes. Se libera el mutex después de cerrar la captura y unir los trabajadores de render. El cierre de AudioControl bloquea nuevas solicitudes, deja al Dispatcher actualizar el estado y espera el desmontaje antes de cerrar la ventana. Si Windows termina la sesión, la aplicación señala la cancelación y el sistema decide el tiempo de cierre.

En 9A la cancelación durante la adquisición de la exclusión se comprueba de nuevo antes de abrir el origen. Detener un destino aún sin trabajador impide su apertura aunque la activación del origen termine después. Se rechazan identificadores con caracteres nulos para evitar truncarlos en la frontera nativa. El reinicio sigue siendo manual.

El monitor de progreso despierta cada **250 ms**. Da al origen hasta **8 s** para adquirir el mutex y abrir e iniciar la captura, y hasta **8 s** a cada destino desde que se le asigna su trabajador. Ese plazo abarca la espera nativa de activación por proceso de **5 s** y deja margen a la creación de hilos, la consulta del formato y la apertura en compartido. Tras el inicio, **3 s** sin progreso en un trabajador indican un bloqueo frente al render cada 5 ms, la captura por evento con respaldo a los 10 ms y las comprobaciones periódicas de 250 ms. La parada general también se escala tras **3 s**. Son umbrales de diagnóstico, con la resolución adicional del monitor y del planificador, y no límites del tiempo que puede tardar un controlador en devolver el control.

Si un destino supera el plazo, se cancela sólo ese trabajador. Si el origen falla o el último destino deja de ser viable, se cancelan todas las copias. Un bloqueo conserva el seguimiento y la exclusión hasta que el trabajador vuelva. Cuando concluye la limpieza, el estado permite reconsiderar un inicio manual. Un fallo de activación por proceso que deja pendiente un callback mantiene el mutex hasta descartar el cliente tardío y liberar la operación. El API público carece de cancelación nativa. [Activación asíncrona de Core Audio](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-activateaudiointerfaceasync)

## Dispositivos, procesos y protección del audio

- **Endpoints.** Se valida cada flujo antes de producir copias y aproximadamente cada 250 ms. Se comprueban estado, dirección y formato de mezcla. WASAPI puede indicar invalidación, cambio de recursos, fallo de servicio o acceso denegado en la siguiente llamada. Cambiar el predeterminado deja la selección atada a sus IDs explícitos. Reconectar un dispositivo vuelve a ofrecerlo al usuario. Si cambió su ID, es necesario seleccionarlo de nuevo. [Errores y formatos de WASAPI](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize)
- **Suspensión.** La notificación de suspensión cancela la sesión. La notificación de reanudación también detiene cualquier sesión que aún quede activa y permite volver a seleccionar una vez liberada. Si no se puede registrar la notificación, se registra el error y siguen aplicándose las comprobaciones y la invalidación de WASAPI. [Notificación de energía .NET](https://learn.microsoft.com/dotnet/api/microsoft.win32.systemevents.powermodechanged)
- **Procesos.** La identidad y el parentesco se comprueban en torno a la activación. El manejador de proceso permite detectar su terminación y la verificación contrasta la creación y el ejecutable. En funcionamiento, se tolera la desaparición de flujos o la falta temporal de paquetes si la identidad sigue siendo verificable. Una identidad contradictoria o un nuevo conflicto del árbol detiene el origen. Los descendientes siguen el alcance de inclusión de Windows. El reinicio de una aplicación requiere una selección explícita. Los dos modos de captura tienen entradas separadas. [Identificación y alcance](APPLICATION_AUDIO_DUPLICATION.md)
- **PCM.** Cada render se prepara con silencio, mantiene su propio prellenado, rampa y cola, y comprueba la cancelación antes de entregar un bloque nuevo. Un fallo no cambia porcentajes, silencios ni la ganancia de otras copias. Los búferes administrados están acotados y se sueltan al salir del trabajador. El audio ya entregado y las llamadas que no han retornado dependen de Windows y del dispositivo. [Ganancia y límites](AUDIO_DUPLICATION_ENGINE.md)

## Diagnóstico local

El estado general y las filas muestran el fallo y qué copias continúan. La vista básica ofrece una acción de recuperación y los detalles de Desarrollador incluyen componente, operación, tipo y, si está disponible, HRESULT. Se registran transiciones, errores de selección, plazos y resultados de intentos de recuperación. El consumidor de archivo recibe hasta 32 eventos pendientes y descarta los más antiguos si se satura. Cada archivo rota a 256 KiB y se guarda una generación anterior. Los eventos contienen categorías y códigos. Se excluyen muestras PCM, rutas, identificadores de endpoints, PID y datos de sesión.

## Evidencia y límites

Las verificaciones de 3F usan PCM sintético, reloj de supervisión manual y adaptadores con fallos inyectables. El ensayo de sincronización existente incluye escenarios de hasta ocho horas virtuales por caso. Se conservan las pruebas de formatos, inicialización parcial, relojes inválidos, cambios rápidos de ganancia, discontinuidades y desbordamiento. Las pruebas nuevas comprueban la exclusión durante un atasco, la activación tardía y la cancelación, la recuperación manual, la pérdida simultánea de salidas, el servicio de audio, el formato, la suspensión y el cierre. Los ensayos de resistencia recorren 100 ciclos por combinación de origen y número de destinos usando la semilla `0x3F`.

La supervisión observa el progreso de trabajadores, no el sonido audible. El controlador puede tardar indefinidamente en devolver una llamada. La verificación del árbol y de las rutas depende de la información disponible de Windows, y los relojes, las rutas externas y los perfiles físicos pueden tener otros comportamientos. El procedimiento de 3G incluye aislamiento entre aplicaciones, eventos reales de Windows, latencia acústica y pruebas prolongadas de COM. [Batería física de 3G](BLOCK_3_VALIDATION.md#batería-integral-de-3g)

## Verificación conjunta 9A y 9B

Sobre la base `a1c1e44`, la referencia pasó 446 pruebas. El cierre pasó 467 sin omisiones, incluidos 400 ciclos de recuperación con semilla fija y las simulaciones de deriva de hasta ocho horas virtuales. La prueba de cuatro destinos compensados (−1.000, −100, +250 y +1.000 ppm) registró cero descartes y cero cuadros ausentes en el modelo de ocho horas.

Muestra con cuatro destinos por origen y procesos de prueba separados, 20 ciclos, 12 s de estabilización y 10 s de observación, siguiendo los comandos de rendimiento de 3F.

| Origen simulado | CPU del proceso en 10 s | Residente / privada (MiB) | Cuadros en cola agregados mín. / media / máx. | Descartes / cuadros faltantes | Inicio / parada media (ms) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Dispositivo | 62,50 ms | 103,43 / 57,58 | 8.489 / 8.801 / 9.261 | 0 / 0 | 1,38 / 0,12 |
| Aplicación | 125,00 ms | 104,99 / 58,76 | 9.104 / 9.515 / 10.148 | 0 / 0 | 16,69 / 0,16 |

El inicio termina al estar lista la primera copia. La aplicación incluye un retraso artificial nominal de 12 ms. Los manejadores del proceso tras recolección pasaron de 376 a 390 y de 377 a 388, respectivamente. Las muestras incluyen el host y los adaptadores simulados. Falta medir el consumo de los eventos WASAPI, la liberación nativa sostenida y el resultado acústico en la [campaña final](RELEASE_VALIDATION.md).

## Resultados de resistencia

El cierre técnico de 3F sobre `7f4e906` repitió la restauración bloqueada y Release con cero advertencias y errores. Pasaron **326 pruebas**, sin fallos ni omisiones. Se usaron exclusivamente flujos simulados y PCM sintético para ejercitar la duplicación. El contraste de las dependencias restauradas con la caché oficial de NuGet no detectó coincidencias con los avisos disponibles. [Alcance de la auditoría](DEPENDENCIES.md)

Cada combinación se ejecutó en un proceso de pruebas distinto. Los 20 cambios rápidos de ganancia de cada ciclo se combinaron con diferentes perfiles, compensación y retardos. Se inyectaron fallos de reproducción, desconexión, formato y servicio con semilla fija. En **400 ciclos**, se inyectaron **124 fallos** y hubo **0 fallos de inicio o reinicio**. Cada ciclo verificó que el adaptador de origen, los renders y la exclusión simulada se liberaron, que la ocupación final fue cero y que los niveles observados se mantuvieron en su intervalo.

| Origen y destinos | Fallos inyectados | Inicio media/máx. (ms) | Parada media/máx. (ms) | RAM / privada al terminar (MiB) | CPU total (ms) | Hilos / manejadores antes de GC final | Manejadores tras GC inicial/final |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Dispositivo · 1 | 30 | 0,41 / 14,00 | 0,03 / 0,82 | 101,12 / 54,37 | 625,00 | 22 / 1.002 | 375 / 386 |
| Dispositivo · 4 | 32 | 0,62 / 14,62 | 0,04 / 0,55 | 105,36 / 58,60 | 484,38 | 23 / 1.905 | 375 / 390 |
| Aplicación · 1 | 30 | 0,46 / 17,88 | 0,03 / 0,93 | 101,42 / 54,29 | 640,62 | 22 / 1.003 | 373 / 384 |
| Aplicación · 4 | 32 | 0,67 / 18,09 | 0,05 / 0,74 | 105,98 / 58,86 | 796,88 | 23 / 1.905 | 375 / 389 |

Los tiempos de inicio llegan hasta la primera copia lista. Los tiempos de parada llegan hasta el desmontaje observado, incluidas las paradas que ya habían concluido por un fallo. El recuento inmediato de manejadores es el del proceso de pruebas y cae al completar la recolección administrada. El recuento tras recolección terminó entre 11 y 15 manejadores por encima del inicio. La prueba verifica el cierre de cada recurso del adaptador simulado, y la caracterización de recursos COM y controladores reales sigue pendiente.

```powershell
foreach ($application in @('False', 'True')) {
    foreach ($count in @(1, 4)) {
        dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~OneHundredSeededRecoveryCycles&DisplayName~application: $application&DisplayName~count: $count" --logger 'console;verbosity=detailed'
    }
}
```

## Rendimiento con copias activas

Se repitió el método de 3D y 3E con un proceso aislado por caso, 20 ciclos previos, 12 s de estabilización y 10 s de observación. En aplicación se conservó el retraso de activación artificial de 12 ms nominales. CPU es el incremento del proceso de pruebas durante 10 s. Las medidas de ocupación suman los cuadros de todos los destinos en cada muestra. El tiempo de inicio termina cuando se confirma la primera copia.

| Origen y destinos | RAM / privada (MiB) | CPU (ms) | Hilos / manejadores | Cuadros en cola mín. / media / máx. | Inicio / parada media (ms) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Dispositivo · 1 | 92,43 / 46,64 | 140,62 | 23 / 395 | 2.127 / 2.290 / 2.390 | 1,04 / 0,06 |
| Dispositivo · 4 | 93,15 / 47,59 | 62,50 | 26–27 / 408–411 | 8.520 / 8.888 / 9.519 | 1,23 / 0,08 |
| Aplicación · 1 | 92,68 / 46,80 | 78,12 | 22–23 / 393 | 2.244 / 2.394 / 2.568 | 17,11 / 0,23 |
| Aplicación · 4 | 93,74 / 47,96 | 125,00 | 26 / 409 | 9.129 / 9.525 / 10.116 | 17,22 / 0,10 |

Hubo **0 cuadros descartados** en los cuatro casos. La capacidad agregada fue **9.600 / 38.400** cuadros con uno y cuatro destinos. El recuento de manejadores tras recolección al inicio, después de los ciclos y tras la muestra fue **375 / 384 / 386**, **373 / 382 / 387**, **373 / 382 / 381** y **375 / 384 / 386**, respectivamente.

| Referencia comparable | Diferencia de RAM / privada en 3F (MiB) | CPU anterior → 3F (ms) |
| --- | ---: | ---: |
| 3D · Dispositivo · 1 | +4,06 / +3,79 | 203,12 → 140,62 |
| 3D · Dispositivo · 4 | +4,54 / +4,27 | 78,12 → 62,50 |
| 3E · Aplicación · 1 | +1,64 / +1,63 | 78,12 → 78,12 |
| 3E · Aplicación · 4 | +2,36 / +2,81 | 109,38 → 125,00 |

La activación media simulada de aplicaciones en 3E fue de 16,91 y 16,73 ms, con paradas de 0,25 y 0,15 ms. Los tiempos de 3F se mantienen en el mismo orden de magnitud. Las muestras incluyen el proceso de pruebas, su planificador y los adaptadores simulados. Cada fila es una medición puntual y la atribución de los cambios de memoria o CPU a un componente concreto requiere instrumentación adicional. [Referencias de 3D y 3E](APPLICATION_AUDIO_DUPLICATION.md#rendimiento-simulado)

```powershell
$env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST = '1'
$env:AUDIOCONTROL_MEASURE_PROCESS_LOOPBACK_TEST = '1'
foreach ($test in @('RepeatedCyclesAndOptionalSyntheticMeasurement', 'ApplicationCaptureCyclesAndOptionalSyntheticPerformance')) {
    foreach ($count in @(1, 4)) {
        dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~$test&DisplayName~count: $count" --logger 'console;verbosity=detailed'
    }
}
Remove-Item Env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST, Env:AUDIOCONTROL_MEASURE_PROCESS_LOOPBACK_TEST
```

## Archivos de 3F

- `AudioControl.Audio` reúne la supervisión y adaptación nativa en `DuplicationEngine.cs`, `DuplicationRenderLane.cs`, `ProcessAudioActivation.cs`, `ProcessLoopbackSource.cs`, `WindowsDuplicationBackend.cs` y `WindowsProcessLoopbackAdapter.cs`.
- `AudioControl.Core` contiene contratos de estado e identidad en `Duplication.cs` y `ProcessLoopbackCatalog.cs`. En `AudioControl.Infrastructure`, `WindowsProcessLoopbackGuard.cs` conserva la verificación nativa y `LocalErrorLog.cs` escribe diagnósticos acotados.
- `AudioControl.App` adapta el cierre, estados, acciones y traducciones en `App.xaml.cs`, `DuplicationView.xaml`, `DuplicationViewModel.cs`, `Resources/Strings.resx` y `Resources/Strings.en.resx`.
- `AudioControl.Tests` añade `DuplicationResilienceTests.cs` y amplía los adaptadores y las aserciones de `DuplicationEngineTests.cs` y `DuplicationProcessTests.cs`.
- Además de este documento, se actualizaron `README.md`, `ARCHITECTURE.md`, `ROADMAP.md`, `DECISIONS.md`, `SECURITY.md`, `DEPENDENCIES.md`, `CHANGELOG.md`, `AUDIO_DUPLICATION_ENGINE.md`, `AUDIO_SYNCHRONIZATION.md`, `APPLICATION_AUDIO_DUPLICATION.md` y `BLOCK_3_VALIDATION.md`.
