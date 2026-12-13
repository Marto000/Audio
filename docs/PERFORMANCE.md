# Rendimiento de AudioControl · 9G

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

## Bloque 10 · juego y reposo

1. Registrar el hash de rc.3, Windows, CPU, GPU, controlador, RAM, resolución, modo de pantalla, energía, refresco, límites de FPS, versión y ajustes del juego. Mantenerlos constantes con las mismas aplicaciones y monitores. Elegir un benchmark local integrado o una repetición determinista de 90 s o más. Evitar red, actualizaciones, superposiciones nuevas y modificaciones del sistema.
2. En C4 medir primero tres arranques y diez minutos de reposo en bandeja. Repetir con Inicio visible sin reproducción y con Mezclador. Cada minuto registrar tiempo de CPU acumulado, memoria privada y residente, GPU por motor, hilos, manejadores y E/S del PID. Comprobar conexiones y bytes del proceso con el Monitor de recursos durante arranque, navegación y reposo. Objetivo de tráfico de Internet de la aplicación de 0 B. Documentar cobertura y cualquier limitación del muestreo.
3. Calentar el juego y las cachés. A corresponde al proceso de AudioControl cerrado y B a rc.3 en bandeja sin procesamiento. Ejecutar al menos cinco pares alternando AB y BA. Repetir el mismo recorrido y sonido. Separar carga y menús. Anotar FPS medios, 1 % bajo, tiempos de cuadro p95/p99 si están disponibles, CPU, GPU y eventos anómalos. Si faltan métricas, indicarlo.
4. Por pareja calcular la pérdida porcentual como 100 × (FPS de A − FPS de B) / FPS de A. Informar mediana, rango y dispersión entre pasadas de control. Si la variabilidad alcanza el 1 % o la diferencia queda dentro del ruido, ampliar la muestra y dejar el objetivo sin acreditar. Revisar también tirones y pérdidas de audio. El objetivo orientativo de pérdida inferior al 1 % sigue pendiente.
5. Conservar por separado una pasada visible y, solo en desarrollo autorizado, otra de duplicación con micrófono manual. Para D4–D6 usar los montajes de la [campaña](RELEASE_VALIDATION.md), comparar tramos estables y comprobar liberación al parar y cerrar. No registrar conversaciones ni transmitir voz. Restaurar los ajustes anotados.
