# Rendimiento de AudioControl · 9G y 10

## rc.7 · Windows 11 x64 · 14 de diciembre de 2026

Comparativa con 55d0d0c mediante `scripts/medir-escritorio.ps1 -Repeticiones 2`. Media de dos ejecuciones instrumentadas por versión, diez sesiones, 16 procesadores lógicos, ventanas de cinco segundos. El arranque incluye el primer renderizado. Las diferencias pequeñas pueden deberse a variación entre ejecuciones.

| Medida | Base | rc.7 |
| --- | ---: | ---: |
| Arranque, primera / segunda ejecución (ms) | 2.023,1 / 1.060,7 | 2.006,5 / 941,2 |
| Inicio, CPU (ms) | 335,94 | 335,94 |
| Inicio, asignaciones (bytes) | 269.880 | 212.720 |
| Mezclador, CPU (ms) | 148,44 | 140,62 |
| Mezclador, asignaciones (bytes) | 716.836 | 674.648 |
| Mezclador, RAM residente (MiB) | 192,71 | 191,48 |
| Oculta, memoria privada (MiB) | 154,50 | 151,60 |
| Oculta, RAM residente (MiB) | 183,61 | 183,87 |
| ZIP comercial (bytes), rc.6B → rc.7 | 60.554.106 | 60.367.941 |
| ZIP validación (bytes), rc.6B → rc.7 | 60.659.940 | 60.473.645 |

Los medidores reutilizan el diccionario de trabajo hasta publicar una lectura distinta. Cada instantánea publicada conserva sus valores. El formato compacto y la guía de validación se cargan al mostrarse. Minimizada y oculta, ambas versiones registraron 0 ms de CPU, 936 bytes asignados y cero bytes de lectura y escritura por ventana. Las pruebas simuladas cubren la pausa del medidor, la retirada de suscripciones y la liberación de la fuente al cerrar. No se acredita estabilidad prolongada.

La comparación de ZIP usa los archivos previos disponibles. Se aumentó la compresión con el SDK existente, sin recortar el runtime. Se conservan NAudio.Wasapi y su dependencia NAudio.Core 2.2.1 para Core Audio. El SDK de pruebas y xUnit siguen fuera de la distribución.

## Consolidación rc.4 · 14 de diciembre de 2026

Prueba `VolumePathTests` aislada en Release. Cuarenta cambios consecutivos del Slider WPF de 30 a 69, separados por Task.Delay(10), con planificación real de Windows. Se cronometra desde SetCurrentValue hasta la llamada de escritura al puerto simulado. Incluye enlace, modelo de vista, temporizador, grupo de hilos con bloqueo y comprobaciones del controlador de endpoint o cola y trabajador de AudioSessionMonitor con SessionVolumeOperation. Sustituye el dispositivo y la sesión COM. Se omiten el evento físico, la activación COM real, el controlador y la reproducción. Se verifica el último valor y la escritura fuera del hilo de interfaz.

| Trayecto | Escrituras rc.3 → rc.4 | Primera desde el inicio (ms) | Última desde su selección (ms) | Mediana y p95 de valores escritos rc.4 (ms) | CPU total del proceso de prueba (ms) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Dispositivo | 1 → 21 | 736,5 → 31,2 | 129,2 → 44,1 | 15,6 y 31,2 | 359,4 → 140,6 |
| Mezclador | 1 → 20 | 731,1 → 38,7 | 127,0 → 33,1 | 15,8 y 22,9 | 218,8 → 125,0 |

La primera y la última escritura y el p95 quedaron por debajo de 50 ms en esta muestra. El Dispatcher no garantiza plazos. La CPU incluye el arnés y compilación en caliente, con duraciones de 748 → 678 ms y 743 → 636 ms. No se observa un aumento en esta comparación corta. Para repetir, usar `dotnet test AudioControl.Tests -c Release --no-restore --filter FullyQualifiedName~VolumePathTests --logger "console;verbosity=detailed"`. La medición de referencia se hizo antes de cambiar producción y de exigir escrituras intermedias en la prueba. Evidencia en `artifacts/phase10-before.log` y `phase10-after.log`.

| Edición convencional | Referencia histórica | e1d862b en esta sesión | rc.4 |
| --- | ---: | ---: | ---: |
| CPU en reposo | 0,0016 % | 0,031 % | 0,028 % |
| Memoria privada en reposo | 148,39 MiB | 155,46 MiB | 150,72 MiB |
| Primer renderizado | 1,73 s | 2,00 s | 1,86 s |
| Instalación | 133,25 MiB | 133,25 MiB | 133,26 MiB |

`scripts/medir-escritorio.ps1 -MinutosReposo 1` en copias públicas instrumentadas con datos temporales, sin acciones de audio. Una muestra de 60 s oculta por versión, 16 procesadores lógicos, 10 y 11 sesiones respectivamente. Ambas escribieron 1.694 bytes durante el minuto. En la copia de referencia se observaron reintentos de lectura de nombre de dispositivo (COM 0xE000020B) y fallo de inicialización de bandeja en el entorno de prueba. La cifra histórica de reposo no se reprodujo en ninguna de las dos ejecuciones. La carga, cachés y sesiones difieren y no se infiere una mejora sostenida. La instalación de validación ocupa 133,52 MiB. Evidencia en `artifacts/phase10-rc3-desktop.log` y `phase10-desktop.log`.

## Mediciones anteriores

Comparación local del 13 de diciembre de 2026 entre `cb30b19` y 9G. Windows x64, 16 procesadores lógicos, SDK 10.0.402. Las cifras de CPU son porcentaje del equipo, calculado como 100 × incremento de tiempo de CPU del proceso / tiempo transcurrido / 16. Memoria privada y conjunto de trabajo al final de cada ventana, en MiB. Una pareja de ejecuciones con los mismos contadores y nueve sesiones existentes. No se estiman intervalos de confianza.

## Interfaz real instrumentada

Desde la raíz, ejecutar `./scripts/medir-escritorio.ps1 -Gpu`. La sonda crea una copia temporal Release pública autónoma, aísla los datos de usuario, observa Core Audio y abre una ventana WPF sin activación ni interacción. Pasa por Inicio, Mezclador, minimizada y oculta. Espera 2,5 s y mide 5 s en cada estado. No modifica volúmenes ni inicia capturas. No forma parte del ZIP. Para la base, extraer `git archive cb30b19` en otra carpeta y copiar los mismos dos archivos de instrumentación de scripts. Para repetir, usar `-Repeticiones 3` y comparar medianas con igual carga y número de sesiones.

| Estado | CPU % antes → después | Privada MiB | Residente MiB | Hilos | Manejadores | Asignación administrada B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Inicio | 0,683 → 0,351 | 157,77 → 158,34 | 184,80 → 184,18 | 27 → 26 | 704 → 701 | 515.984 → 254.688 |
| Mezclador | 0,273 → 0,136 | 157,48 → 158,46 | 187,91 → 187,06 | 27 → 26 | 707 → 701 | 1.219.720 → 897.952 |
| Minimizada | 0,000 → 0,000 | 151,27 → 151,15 | 180,16 → 178,59 | 26 → 26 | 704 → 701 | 936 → 936 |
| Oculta | 0,000 → 0,000 | 149,44 → 152,06 | 179,95 → 179,57 | 24 → 24 | 702 → 699 | 936 → 936 |

- En primer plano se eliminaron animaciones continuas del medidor, trabajo de vistas ocultas y asignaciones por agrupación. Se mantienen los 125 ms mínimos entre lecturas útiles. En segundo plano el tiempo de CPU quedó por debajo de la resolución de la muestra. El objetivo del 0,2 % en reposo requiere una ventana más larga. Inicio con sesiones supera esa referencia.
- Arranque hasta el primer ContentRendered de WPF, 1.816,0 → 1.756,5 ms. Asignación acumulada al llegar allí, 16.718.136 → 17.262.888 B. La caché y el arranque de los contadores influyen. No se acredita una mejora sostenida del arranque.
- Máximo observado de un motor de GPU del PID, 0,1808 → 0,1782 %. Get-Counter solicita 25 muestras a intervalos de un segundo. Cobertura parcial, sin incluir el compositor de Windows. Sin inferencia sobre FPS. GetProcessIoCounters registró 0 B de lectura y escritura en las ocho ventanas estabilizadas. No mide directamente sectores de disco ni incluye el arranque.
- La memoria privada oculta subió 2,62 MiB y excede el objetivo de 60 MB. Ocultar conserva el proceso, el runtime, WPF, recursos gráficos y observadores. No se ha aislado cuánto corresponde a cada uno. No se fuerza recolección ni se recorta artificialmente el conjunto de trabajo. Quedan pendientes el perfil de retención prolongado y el objetivo de 200 MB con todos los módulos reales.

## Procesamiento con dispositivos simulados

Medición del proceso de pruebas .NET 10.0.13, separado de WPF. Cuatro destinos mono simulados, luego coexistencia con tono mono de 48 kHz en paquetes de 480 muestras con la cadena de 9F, por último solo el tono. Cada fase espera 1,5 s y mide 6 s. Las cifras incluyen el arnés y su planificación. No se deben sumar al escritorio ni extrapolar a WASAPI o a la calidad acústica.

| Caso | CPU % antes → después | Privada MiB | Residente MiB | Hilos | Manejadores finales |
| --- | ---: | ---: | ---: | ---: | ---: |
| Duplicación | 0,081 → 0,098 | 62,52 → 60,95 | 109,39 → 107,13 | 26 → 26 | 420 → 418 |
| Ambas funciones | 0,277 → 0,130 | 62,12 → 61,50 | 109,57 → 107,66 | 27 → 27 | 424 → 424 |
| Micrófono | 0,016 → 0,016 | 61,33 → 60,69 | 108,43 → 106,66 | 22 → 22 | 419 → 419 |

La diferencia en duplicación equivale a unos 16 ms de CPU. No se modificó el DSP y no se atribuyen las diferencias de estas muestras cortas a una mejora del motor. El ensayo aislado de 10.000 cambios en un grupo de 24 sesiones pasó de 30.003 a 20.003 notificaciones y de 1.040.000 a 0 B asignados en el hilo del bucle. Su duración pasó de 32,09 a 41,83 ms. La ventaja verificable aquí es la reducción de eventos y asignaciones.

Ejecutar tras `./scripts/validar.ps1` en una consola temporal. Para medir la base, aplicar en la copia de trabajo aislada el punto `artifacts/phase9g-recovery/01-benchmarks.patch` antes de compilar y usar la sonda de escritorio actual.

```powershell
$env:AUDIOCONTROL_9G_MEASURE='1'
$env:AUDIOCONTROL_STRESS_DUPLICATION_TEST='1'
$env:AUDIOCONTROL_MEASURE_DUPLICATION_TEST='1'
foreach ($filter in 'SyntheticCombinedLoad|FullyQualifiedName~SyntheticMeterCost','FrequentGainAndMuteChangesKeepFourBuffersBounded','RepeatedCyclesAndOptionalSyntheticMeasurement') {
    dotnet test AudioControl.slnx -c Release --no-build --no-restore --filter "FullyQualifiedName~$filter" --logger 'console;verbosity=detailed'
    if ($LASTEXITCODE) { throw 'Fallo en el ensayo' }
}
```

Estrés de cuatro destinos durante 120 s con 6.001 cambios de ganancia y silencio. Pico conjunto de 9.421 cuadros sobre 38.400 de capacidad. Sin descartes ni desbordamientos. CPU acumulada de 1.218,75 ms. Memoria privada de 64,36 a 64,19 MiB y manejadores de 410 a 419 durante la ejecución.

En otra ejecución se hicieron 20 ciclos por configuración y una medición adicional por lote, con 4, 2, 3 y 1 destinos, en ese orden. El proceso empezó con 372 manejadores. Tras cada cierre y recolección en el arnés registró 383, 384, 384 y 383. Todos los adaptadores simulados se liberaron. No se aprecia crecimiento sostenido tras el primer lote. La prueba no descarta fugas nativas durante sesiones largas. Repetir D4–D6 con instrumentación física.

## Distribución

| Medición en bytes | ZIP de 9F | rc.3 | Reducción |
| --- | ---: | ---: | ---: |
| Archivo comprimido | 63.714.264 | 60.527.317 | 5,00 % |
| Archivos de la instalación activa | 147.762.368 | 139.720.682 | 5,44 % |

Se limitaron los recursos satélite a ES/EN. El ZIP pasó de 415 a 271 entradas. La suma de longitudes de 9F procede del ZIP. En rc.3 se midieron directamente los archivos instalados en la prueba temporal y la suma coincide con la del ZIP descomprimido. Son 133,25 MiB lógicos, por debajo de 250 MB. No incluyen redondeo por clúster, datos personales, ZIP, espacio de preparación ni las copias anteriores que se conservan al actualizar.

## Bloque 10 · comprobaciones del 13/12/2026

Base 4d34cef en Windows 11 x64 26300.10248, 16 procesadores lógicos, nueve sesiones. Se conserva la medición de GPU de 9G para el mismo árbol. Las pasadas siguientes utilizan una copia pública instrumentada en un directorio temporal con preferencias aisladas. Sin activar micrófono, renderizar audio ni cambiar dispositivos.

### Reposo, E/S y conexiones

Ejecutar `./scripts/medir-escritorio.ps1 -Red -MinutosReposo 5`. El proceso externo consulta la tabla TCP/UDP numérica de Windows aproximadamente una vez por segundo y conserva únicamente contadores relativos al PID. Se incluyen arranque, Inicio, Mezclador, minimización y ocultación. La medición GPU se realiza en otra pasada para no interrumpir el muestreo.

| Fase | CPU del equipo | Privada MiB | Residente MiB | Hilos | Manejadores |
| --- | ---: | ---: | ---: | ---: | ---: |
| Inicio | 0,351 % | 156,86 | 184,18 | 27 | 701 |
| Mezclador | 0,176 % | 157,18 | 187,02 | 27 | 703 |
| Minimizada, 5 s | 0,000 % | 150,58 | 178,96 | 26 | 700 |
| Oculta, fin de cinco minutos | 0,0016 % media | 148,39 | 175,52 | 17 | 710 |

Arranque instrumentado en 1.733,5 ms. En 300,045 s adicionales de reposo se consumieron 78,12 ms de CPU. Se cumple el objetivo orientativo de CPU de reposo en esta muestra. Privada entre 147,64 y 152,27 MiB, manejadores entre 688 y 710 en las cinco lecturas. El repunte de manejadores merece seguimiento en C4. Los contadores de E/S registraron 0 B en las ventanas estabilizadas. El muestreo de red obtuvo **325 lecturas válidas, ninguna con extremos TCP o UDP del proceso**. No es una captura continua de tráfico. Puede perder actividad breve y el entorno restringe la red. Confirmar con la instalada en C4. Evidencia local en `artifacts/phase10-idle.log`.

### Retención y uso combinado

- `./scripts/medir-escritorio.ps1 -Navegar` realiza cuatro lotes de 25 ciclos Inicio → Perfiles → Preferencias → Mezclador. La privada al final de cada lote fue 178,29 / 192,92 / 186,64 / 194,68 MiB. Al ocultar, 193,04 MiB privados y 225,29 MiB residentes. Objetos GDI y USER estables en 25 y 27. Los intervalos de CPU registrados tras cada lote son de estabilización.
- Una segunda pasada con `-Navegar -MedirRetencion` fuerza recolección solo en la copia de diagnóstico después de cada lote. El tamaño administrado tras recolección fue 11.551.808 / 10.553.928 / 10.554.960 / 10.536.560 B. El GC conservó unos 64,37 MiB comprometidos desde el segundo lote. Al ocultar seguían 183,31 MiB privados. No se aprecia retención administrada creciente en estos ciclos. La diferencia incluye memoria comprometida y componentes nativos sin desglose individual. Forzar GC o recortar la memoria residente no resuelve el objetivo de 60 MB. Se mantienen la carga diferida y las cachés limitadas. No se introducen ajustes de memoria en el producto. Evidencias en `phase10-navigation.log` y `phase10-retained.log` bajo artifacts.
- En una consola temporal, tras compilar, establecer `$env:AUDIOCONTROL_10_SOAK='1'` y ejecutar `dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~SyntheticCombinedLoad --logger 'console;verbosity=detailed'`. Cuatro destinos y entrada sintética con DSP durante 180,031 s reales. CPU del proceso de pruebas de 0,088 / 0,055 / 0,046 % por minuto, media del 0,063 %. Privada de 64,51 a 61,07 MiB, residente final de 107,16 MiB, 24 hilos y 421 manejadores finales frente a 419 iniciales. Sin descartes ni desbordamientos. Véase `artifacts/phase10-combined.log`. Las mediciones están aisladas de WPF y de los controladores reales.
- La suite se ejecutó con `AUDIOCONTROL_9F_STRESS=1` y `AUDIOCONTROL_MEASURE_PROCESS_LOOPBACK_TEST=1`. Se procesaron 180.000 paquetes estéreo de 10 ms, equivalentes a 30 minutos de señal sintética acelerada. Se validaron continuidad, límite de pico y 0 B asignados en el bucle de DSP. Esta equivalencia no mide 30 minutos de funcionamiento físico. Los cuatro montajes N y la coexistencia siguen pendientes.

## Bloque 10 · juego y reposo

1. Registrar el hash de rc.3, Windows, CPU, GPU, controlador, RAM, resolución, modo de pantalla, energía, refresco, límites de FPS, versión y ajustes del juego. Mantenerlos constantes con las mismas aplicaciones y monitores. Elegir un benchmark local integrado o una repetición determinista de 90 s o más. Evitar red, actualizaciones, superposiciones nuevas y modificaciones del sistema.
2. En C4 aprovechar las reaperturas de C1 para anotar tres arranques. Con la instalada, usar el [muestreo C4](RELEASE_VALIDATION.md) durante diez minutos en bandeja. El CSV recoge CPU acumulada y por intervalo, privada, residente, hilos, manejadores y número de extremos TCP/UDP por minuto. ND indica falta de cobertura. Observar GPU y E/S al abrir Inicio y Mezclador. Comprobar conexiones y bytes del proceso con el Monitor de recursos durante arranque, navegación y reposo. Objetivo de tráfico de Internet de la aplicación de 0 B. Documentar cobertura y cualquier limitación del muestreo.
3. Calentar el juego y las cachés. A corresponde al proceso de AudioControl cerrado y B a rc.3 en bandeja sin procesamiento. Ejecutar al menos cinco pares alternando AB y BA. Repetir el mismo recorrido y sonido. Separar carga y menús. Anotar FPS medios, 1 % bajo, tiempos de cuadro p95/p99 si están disponibles, CPU, GPU y eventos anómalos. Si faltan métricas, indicarlo.
4. Por pareja calcular la pérdida porcentual como 100 × (FPS de A − FPS de B) / FPS de A. Informar mediana, rango y dispersión entre pasadas de control. Si la variabilidad alcanza el 1 % o la diferencia queda dentro del ruido, ampliar la muestra y dejar el objetivo sin acreditar. Revisar también tirones y pérdidas de audio. El objetivo orientativo de pérdida inferior al 1 % sigue pendiente.
5. La hoja `juego.csv` está junto a `resultados.csv`. Para crearla en otra copia o analizarla, ejecutar `./scripts/campana-final.ps1 -Resultados $hoja -Juego`. Usar UTF-8 y separador de punto y coma. En cada pareja anotar el mismo código de escena y duración entera en segundos. Escribir FPS medios en FPS, 1 % bajo en Bajo1 y percentiles 95 y 99 de duración de fotograma en milisegundos en P95ms y P99ms. Los sufijos A y B indican la condición, incluso al invertir el orden. Se admite coma o punto decimal. No estimar percentiles a partir del FPS medio. Si el juego no proporciona datos suficientes, conservar los disponibles y marcar la limitación.
6. El script comprueba la secuencia AB, BA, AB, BA, AB, admite más parejas alternas, compara medianas y calcula la dispersión de control como 100 × (máximo A − mínimo A) / mediana A. No inicia juegos ni aprueba C4 automáticamente. **No se han medido FPS reales**. Los datos de ensayo del analizador se aislaron de la hoja de rc.3.
7. Conservar por separado una pasada visible y, solo en desarrollo autorizado, otra de duplicación con micrófono manual. Para D4–D6 usar los montajes de la [campaña](RELEASE_VALIDATION.md), comparar tramos estables y comprobar liberación al parar y cerrar. No registrar conversaciones ni transmitir voz. Restaurar los ajustes anotados.
