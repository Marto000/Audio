# Procesamiento experimental de micrófono · 9D

9D consolida la captura de 4A y la cadena administrada de 4B–4D. Las pruebas físicas siguen reservadas a la campaña final. [Captura y protocolo conjunto](MICROPHONE_CAPTURE.md#validación-física-conjunta-4a4d)

La descripción siguiente corresponde a 9D. [9F](VOICE_ISOLATION_RESEARCH.md) añade al paso 1 una opción excluyente con historial de análisis acotado, protección de armónicos y salida gradual al desactivarla. La reducción convencional conserva su comportamiento.

## Flujo y valores

El trabajador conserva el formato y los canales del endpoint hasta decodificar cada trama. Convierte a valores normalizados de doble precisión en un espacio de dos muestras de pila y mantiene el camino transparente para medición si los filtros están desactivados. Así se preservan PCM32 y Float32 sin recodificar, mezclar a mono o remuestrear. El PCM ocupa como máximo los 256 KiB de 4A. Las etapas mantienen coeficientes, memorias de filtro y detectores de capacidad fija, sin colas, ventanas de muestras, ni anticipación. Las etapas estiman nivel a partir de ambos canales y aplican ganancias vinculadas.

| Orden | Parámetro inicial al activar | Comportamiento |
| --- | --- | --- |
| 0. Paso alto opcional | 80 Hz, entre 50 y 180 Hz | Filtro de primer orden por canal para componente continua y graves. Transición de mezcla y frecuencia con constante de 8 ms. Es la única ecualización añadida. No hay evidencia acústica para fijar otras bandas. |
| 1. Reducción de ruido | Intensidad 60 %, entre 0 y 100 % | Tres bandas complementarias de primer orden, mínimos de energía en ventanas sucesivas de unos 80 ms, estimación de ruido acotada y reducción progresiva por banda. La atenuación por banda se limita a unos 14 dB a máxima intensidad. Ante una potencia de banda superior a ocho veces el fondo, la atenuación retrocede con constante de 2 ms para preservar ataques. Es reducción convencional de ruido estacionario. |
| 2. Actividad y puerta | Umbral −44 dBFS, entre −65 y −20 dBFS | Estima actividad por energía. El mayor de umbral manual y ruido aprendido más 10 dB abre la puerta. Histéresis 4 dB, ataque de ganancia 2 ms, mantenimiento 140 ms (40–500 ms), liberación 85 ms y atenuación al cerrar de 18 dB (6–36 dB). El estimador puede activarse por separado. La puerta lo utiliza siempre que está activa. |
| 3. Ganancia manual | 0 dB, entre −18 y +18 dB | Ajuste precompresor con rampa de 10 ms. |
| 4. Ganancia automática | Objetivo −24 dBFS, entre −36 y −12 dBFS | Seguidor de energía de 40 ms, ajuste de 100/350 ms y multiplicador acotado a −12/+9 dB. El nivel se compara con −48 dBFS antes de la ganancia manual. Por debajo de ese umbral o con la puerta cerrada no se pide refuerzo. El refuerzo residual decae al cerrar con constante de 20 ms. |
| 5. Compresión | Umbral −18 dBFS, ratio 3:1, ataque 10 ms y liberación 150 ms | Compresor de pico con transición cuadrática entre 0,8 y 1,2 veces la amplitud del umbral. Fuera de la transición conserva la relación elegida. Ajustes de −48 a −6 dBFS, 1:1 a 10:1, ataque 2–100 ms y liberación 40–1.000 ms. |
| 6. Limitador | Techo −1 dBFS, entre −12 y −0,1 dBFS | Ataque inmediato y recuperación con el ajuste de liberación del compresor. Con cualquier efecto activo hay un techo base de −0,1 dBFS, ajustable al activar el limitador. Se limita la muestra digital sin anticipación ni estimación true peak. No recupera una entrada ya saturada. |

La puerta consume el contrato interno de estimación de actividad. Un futuro detector neuronal podrá sustituir al estimador de energía y deberá acotar su propio estado y declarar el retardo de sus ventanas.

La reducción de ruido precede a la puerta para que el detector reciba menos ruido estacionario. La puerta se coloca antes de la ganancia automática para reducir el efecto del ruido de fondo sobre su estimación. La compresión controla los picos después de las ganancias y el limitador se aplica al final. Las opciones se leen como una instantánea validada por paquete, sin bloqueo del hilo de procesamiento. Las discontinuidades y los descartes reinician los estados de filtro. Los cambios de parámetros e inhabilitación individual usan rampas cuando hay otros efectos procesando. Al desactivar todos los efectos o restablecer, el paso vuelve a ser transparente inmediatamente. Los ajustes empiezan desactivados en cada arranque. Solo una orden expresa guarda una copia de los parámetros y conmutadores en un perfil local. Cargar esa copia normaliza los valores y actualiza la cadena sin abrir flujos ni aplicar ajustes de Windows. La selección de entrada, el audio y las medidas quedan fuera de esa copia.

La interfaz muestra niveles agregados de entrada y salida, saturación a escala digital, estado de actividad estimada y atenuación máxima de compresor y limitador durante la última ventana. Los niveles de salida provienen de muestras float normalizadas sin cuantizar a PCM de salida. Los picos Float32 finitos de magnitud superior a 4 se reducen proporcionalmente en ambos canales antes del DSP. La medición original se conserva. Los valores no finitos se cuentan y se sustituyen por cero. El silencio declarado vacía las memorias de muestras y permite avanzar a las envolventes. Todos los resultados son volátiles. No hay destino de reproducción o captura para terceros.

## Alcance de las simulaciones

Se probaron ráfagas moduladas, silencio, cambios de parámetros concurrentes, activación por etapa, saturación, valores no finitos y combinación de filtros. Se comprobó el ataque al comenzar una ráfaga representativa y el mantenimiento de colas débiles y pausas breves. Pueden atenuarse voces débiles con ruido elevado, vocales muy sostenidas y componentes útiles con energía similar al ruido aprendido. El detector de energía puede responder a música, golpes y otras voces. La validación perceptiva necesitará un mecanismo autorizado de escucha comparativa.

Las mediciones de entrada/salida describen amplitud digital. La reducción estimada, el tiempo de cálculo y el límite por muestra carecen de equivalencia directa con presión sonora, eficacia perceptiva o latencia acústica. El paso transparente evita aplicar DSP, incluso si se mantiene activada solo la estimación de actividad.

## Medición sintética de 9D

El cierre de 9D pasó 510 pruebas (488 anteriores y 22 nuevas) sin fallos ni omisiones. Restauración bloqueada y Release con cero errores y advertencias. El conjunto terminó en 49,5 s. [Cobertura de la auditoría NuGet](DEPENDENCIES.md#auditoría-de-9d--12-de-diciembre-de-2026)

Se reutilizó el ensayo por etapas de 4B–4D antes y después del cambio en Release, con señal determinista estéreo a 48 kHz. El camino crítico solicita optimización directa al JIT y evita recalcular ganancias ya estabilizadas. Los tiempos dependen del calentamiento, la planificación y el equipo. Son muestras puntuales, sin garantía de rendimiento sostenido.

| Trabajo sintético | Base 38d8786 | 9D |
| --- | ---: | ---: |
| 5 s en paso directo, tiempo de pared | 20,03 ms | 6,20 ms |
| 5 s con la cadena de 4B–4D, tiempo de pared | 98,19 ms | 33,22 ms |
| Asignaciones en el hilo durante ambos lotes | 0 B | 0 B |
| Ruido estacionario de prueba a 48 kHz, intensidad del 80 % | −8,87 dB | −8,87 dB |
| Amplitud conservada del tono útil a 48 kHz | 96,53 % | 97,43 % |

En una ejecución aislada con el paso alto y todos los efectos, tras 200 paquetes de calentamiento, 1.000 paquetes de 10 ms ocuparon 99,44 ms de pared y 93,75 ms de CPU del proceso de pruebas. Tiempo por paquete de 0,0977 ms de mediana, 0,1105 ms en el percentil 95 y 0,3085 ms máximo. Cero asignaciones en el hilo y cero descartes. Reproducible con `SyntheticPacketBudgetAndAllocations`, `SyntheticPerStageCost` y `StationaryFanLikeNoiseIsReducedWithoutDiscardingTheUsefulTone` y el registro de consola detallado de dotnet test.

Estos tiempos cubren decodificación, procesamiento y medición en memoria. Excluyen el dispositivo, la espera de WASAPI, reproducción y transporte. Se mantiene un solo búfer administrado de captura de hasta 256 KiB y ninguna cola adicional de audio. Los filtros tienen respuesta temporal y de fase. La latencia acústica y la calidad perceptiva siguen pendientes.

## Verificación sintética histórica de 4B–4D

Resultados medidos en el proceso de pruebas, con audio sintético y sin hardware de captura. Las cifras de CPU del proceso tienen resolución de muestreo limitada y pueden incluir actividad de ejecución de pruebas. Los parámetros no se persisten y las mediciones de esta fase no sustituyen los resultados físicos de 4A.

Con una intensidad del 80 %, la mezcla determinista de ruido parecido a un ventilador y un tono útil obtuvo −8,87 dB de atenuación del ruido en los cuatro casos medidos. Se conservó el 93,87 % de la amplitud del tono a 8 kHz, el 96,48 % a 44,1 kHz, el 96,53 % a 48 kHz y el 96,94 % a 192 kHz. El tono permite aislar el componente útil para medirlo y la prueba no representa una evaluación de voz real.

| Configuración en una ejecución aislada | Pared por 5 s de señal (ms) | CPU del proceso (ms) |
| --- | ---: | ---: |
| Paso transparente | 20,61 | 31,25 |
| Reducción de ruido | 37,83 | 46,88 |
| Actividad y puerta | 31,32 | 31,25 |
| Ganancia manual | 24,38 | 15,62 |
| Ganancia automática | 28,83 | 31,25 |
| Compresor | 31,06 | 31,25 |
| Limitador | 28,07 | 31,25 |
| Cadena completa | 78,63 | 78,12 |

Cada fila procesó 240.000 tramas estéreo a 48 kHz. La cadena completa alcanzó unas 64 veces el ritmo de entrada en esta muestra sintética, con cero descartes y cero bytes asignados por el hilo durante los lotes medidos. Memoria residente del proceso de pruebas, de 93,70 a 94,91 MiB. Memoria privada, de 52,03 a 52,66 MiB. Se verificó también un paquete estéreo de capacidad máxima a 192 kHz sin asignaciones en el hilo de procesamiento.

La validación completa pasó 395 pruebas (365 existentes y 30 nuevas), con 0 fallos y 0 omisiones. El propietario confirmó de forma independiente esos resultados, restauración y Release correctas y una ejecución de 49,5 s. También confirmó la verificación en 0,9 s del parche previo de 38 archivos. El presupuesto consumido fue 0 € y no se incorporaron dependencias. Restauración bloqueada y Release correctas, con 0 errores. Release comunicó cinco avisos NU1900, incluido el proyecto temporal WPF. La consulta de auditoría quedó no concluyente (código 3 del script).
