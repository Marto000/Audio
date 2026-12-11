# Procesamiento experimental de micrófono · 4B–4D

La entrega agrupa la captura de 4A con DSP administrado y controles experimentales. El propietario aplazó las pruebas físicas de las cuatro fases hasta la campaña final. [Captura y protocolo conjunto](MICROPHONE_CAPTURE.md#validación-física-conjunta-4a4d)

## Flujo y valores

El trabajador conserva el formato y los canales del endpoint hasta decodificar cada trama. Convierte a valores normalizados de doble precisión en un espacio de dos muestras de pila y mantiene el camino transparente para medición si los filtros están desactivados. Así se preservan PCM32 y Float32 sin recodificar, mezclar a mono o remuestrear. El PCM ocupa como máximo los 256 KiB de 4A. Las etapas mantienen coeficientes, memorias de filtro y detectores de capacidad fija, sin colas, ventanas de muestras, ni anticipación. Las etapas estiman nivel a partir de ambos canales y aplican ganancias vinculadas.

| Orden | Parámetro inicial al activar | Comportamiento |
| --- | --- | --- |
| 1. Reducción de ruido | Intensidad 60 %, entre 0 y 100 % | Tres bandas complementarias de primer orden, mínimos de energía en ventanas sucesivas de unos 80 ms, estimación de ruido acotada y reducción progresiva por banda. La atenuación por banda se limita a unos 14 dB a máxima intensidad. La separación por bandas atenúa ventiladores y ruido estacionario cuando su energía se concentra fuera de la señal útil. |
| 2. Actividad y puerta | Umbral −44 dBFS, entre −65 y −20 dBFS | Estima actividad por energía. El mayor de umbral manual y ruido aprendido más 10 dB abre la puerta. Histéresis 4 dB, ataque de ganancia 2 ms, mantenimiento 140 ms, liberación 85 ms y atenuación máxima 18 dB. El estimador puede activarse por separado. La puerta lo utiliza siempre que está activa. |
| 3. Ganancia manual | 0 dB, entre −18 y +18 dB | Ajuste precompresor con rampa de 10 ms. |
| 4. Ganancia automática | Objetivo −24 dBFS, entre −36 y −12 dBFS | Seguidor de energía de 40 ms, ajuste de 100/350 ms y multiplicador acotado a −12/+9 dB. El nivel estimado por debajo de −48 dBFS deja de solicitar amplificación. |
| 5. Compresión | Umbral −18 dBFS, ratio 3:1, ataque 10 ms y liberación 150 ms | Compresor de pico con rodilla definida por el umbral. Ajustes de −48 a −6 dBFS, 1:1 a 10:1, ataque 2–100 ms y liberación 40–1.000 ms. |
| 6. Limitador | Techo −1 dBFS, entre −12 y −0,1 dBFS | Ataque inmediato y recuperación con el ajuste de liberación del compresor. Límite por muestra digital, sin anticipación ni estimación true peak. |

La puerta consume el contrato interno de estimación de actividad. Un futuro detector neuronal podrá sustituir al estimador de energía y deberá acotar su propio estado y declarar el retardo de sus ventanas.

La reducción de ruido precede a la puerta para que el detector reciba menos ruido estacionario. La puerta se coloca antes de la ganancia automática para reducir el efecto del ruido de fondo sobre su estimación. La compresión controla los picos después de las ganancias y el limitador se aplica al final. Las opciones se leen como una instantánea validada por paquete, sin bloqueo del hilo de procesamiento. Las discontinuidades y los descartes reinician los estados de filtro. Los cambios de parámetros e inhabilitación individual usan rampas cuando hay otros efectos procesando. Al desactivar todos los efectos o restablecer, el paso vuelve a ser transparente inmediatamente. Los ajustes se conservan solo durante la ejecución de la aplicación y comienzan todos desactivados en un nuevo arranque.

La interfaz muestra niveles agregados de entrada y salida, saturación a escala digital, estado de actividad estimada y atenuación máxima de compresor y limitador durante la última ventana. Los niveles de salida provienen de muestras float normalizadas sin cuantizar a PCM de salida. Todos los resultados son volátiles. No hay destino de reproducción o captura para terceros.

## Alcance de las simulaciones

Se probaron ráfagas moduladas, silencio, cambios de parámetros concurrentes, activación por etapa, saturación, valores no finitos y combinación de filtros. Se comprobó el ataque al comenzar una ráfaga representativa y el mantenimiento de colas débiles y pausas breves. Pueden atenuarse voces débiles con ruido elevado, vocales muy sostenidas y componentes útiles con energía similar al ruido aprendido. El detector de energía puede responder a música, golpes y otras voces. La validación perceptiva necesitará un mecanismo autorizado de escucha comparativa.

Las mediciones de entrada/salida describen amplitud digital. La reducción estimada, el tiempo de cálculo y el límite por muestra carecen de equivalencia directa con presión sonora, eficacia perceptiva o latencia acústica. El paso transparente evita aplicar DSP, incluso si se mantiene activada solo la estimación de actividad.

## Verificación sintética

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
