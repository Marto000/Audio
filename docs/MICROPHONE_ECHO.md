# Referencia experimental de cancelación de eco · 4E

El prototipo `MicrophoneEchoReference` recibe captura y referencia sintéticas en memoria. Es interno al módulo Audio y la aplicación no lo instancia. La entrega carece de captura de reproducción, ruta de salida, controles AEC y cambios de activación en Windows.

## Contrato y alcance

- **Referencia y alineación.** El llamador entrega paquetes mono de reproducción con posición de trama y proporciona la posición de reproducción correspondiente al comienzo de cada paquete de captura, la razón entre ambos relojes y el retardo estimado. El núcleo compensa el retardo de hasta 250 ms e interpola posiciones fraccionarias para corregir diferencias de ±1.000 ppm alrededor de la misma tasa nominal. El retardo y la razón son entradas del ensayo. La convergencia con estimaciones derivadas de dispositivos queda pendiente.
- **Adaptación.** FIR causal adaptativo NLMS de hasta 256 coeficientes. El detector de conversación simultánea usa potencias suavizadas, congela la adaptación y conserva la sustracción de la estimación anterior durante ese intervalo. Los límites de norma, predicción y finitud protegen frente a divergencias y datos inválidos. Si falta referencia, la salida conserva la captura finita y el filtro se reinicia según el estado de la discontinuidad.
- **Ciclo de vida.** Un solo propietario alimenta y procesa los paquetes de forma serial. Un cambio de endpoint requiere `Reset()` para abrir una nueva época. Los saltos de reproducción, captura o alineación invalidan el estado anterior. El arreglo de referencia y el estado adaptativo se borran al reiniciar toda la época.
- **Límites.** De 8 a 48 kHz, paquetes de hasta 1.024 tramas y hasta medio segundo de referencia. Los tres arreglos del prototipo suman como máximo 100.104 bytes, excluyendo cabeceras, estado fijo y búferes del llamador. El coste por trama adaptada crece linealmente con el número de coeficientes. A 48 kHz, 256 coeficientes cubrirían unos 5,33 ms de respuesta residual, además del retardo compensado.
- **Privacidad.** La referencia se mantiene en un anillo de capacidad fija, sin archivos, PCM persistente, servicios externos ni diagnóstico de señal. El filtro expone contadores de tramas procesadas, en paso directo y con conversación simultánea estimada.

## Revisión de 9D

Se conserva la referencia de 4E en simulación. La posición de captura usada para detectar saltos en 9D no proporciona el flujo de reproducción ni su relación temporal con la entrada. La referencia sintética sigue dependiendo del retardo aportado y puede empeorar el residuo si está mal alineada. Se mantienen los ensayos de desalineación, doble voz y reinicio. No se conecta la salida del procesador a altavoces ni se incorpora escucha, captura de referencia real o cancelación en vivo.

## F13 · rc.6B

`SyntheticClockAlignmentBenchmark` alimenta dos estimadores de duplicación con orígenes distintos y cuatro segundos de marcas QPC sintéticas ideales. Con deriva de +500 ppm, ruido de sensor y retardo conocido de 734 tramas a 16 kHz, la reducción de eco (ERLE) pasó de −1,48 a 42,58 dB al usar la razón estimada. En la prueba separada con 25 ms de error de retardo fue −1,20 dB. El ensayo de 256 coeficientes procesó tres segundos a 48 kHz en 471 ms, sin asignaciones en el bucle.

El backend de duplicación conserva marcas de tiempo. El de micrófono descarta la [marca QPC de GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer). Faltan una referencia real de cada salida, la correspondencia de épocas y una estimación validada del retardo acústico. Se mantiene la AEC desconectada. La [licencia de WebRTC](https://webrtc.googlesource.com/src/+/refs/heads/main/LICENSE) permite redistribuir con condiciones, con [patentes de alcance limitado](https://webrtc.googlesource.com/src/+/refs/heads/main/PATENTS). La revisión comercial del binario y de sus dependencias sigue pendiente. No se integra AEC3 ni se inicia captura adicional.

## F13 · rc.6C · a8e725e

La [API de WebRTC](https://webrtc.googlesource.com/src/+/refs/heads/main/api/audio/audio_processing.h) recibe PCM en bloques de unos 10 ms. Se necesita alimentar ProcessReverseStream con la reproducción, relacionarla con la captura y comunicar el retardo mediante set_stream_delay_ms antes de ProcessStream. WindowsMicrophoneBackend sigue descartando QPC y carece de ese flujo sincronizado. Se detiene AEC3 sin activar captura adicional.

La licencia BSD indicada arriba cubre el código WebRTC. El [grafo de AEC3](https://webrtc.googlesource.com/src/+/refs/heads/main/modules/audio_processing/aec3/BUILD.gn) incluye [Abseil bajo Apache-2.0](https://github.com/abseil/abseil-cpp/blob/master/LICENSE) y FFT Ooura. Quedan pendientes los avisos y licencias del grafo exacto, incluida Ooura, y de cualquier recurso adicional del binario seleccionado. No se seleccionaron pesos externos ni se autorizó redistribución del conjunto.

En SyntheticClockAlignmentBenchmark, con la misma deriva corregida de +500 ppm de rc.6B, el prototipo **NLMS** obtuvo 42,58 dB de ERLE con el retardo exacto, 38,51 dB al subestimarlo 1 ms y −0,73 dB al sobreestimarlo 1 ms. El filtro causal puede añadir retardo pero no anticipar muestras. La regresión comprueba esa asimetría. Estos valores solo caracterizan la simulación local.

## Decisión de integración

Para una futura referencia autorizada, observar las posiciones de ambos flujos respecto a QPC, extrapolarlas a una época común, medir el retardo efectivo y ajustar la razón lentamente. La referencia debe representar la señal que llega a cada salida, incluidos ganancia, buffers y retardo. Las fuentes múltiples con relojes y colas independientes requieren una respuesta y una referencia por camino o una combinación calibrada. Los ensayos de 4E cubren un camino lineal y un dispositivo simulado. Falta instrumentar la estimación de relojes y el retardo real y comprobar eco reverberante, saturación, doble voz difícil, referencia imprecisa y varias salidas.

El prototipo sirve para verificar alineación, adaptación y recuperación. AEC3 sigue como opción externa para evaluar procesamiento multibanda, estimación de retardo, control de deriva y supresión de eco residual. La comparación deberá utilizar el mismo conjunto de señales y mediciones. [Posición de dispositivo y QPC](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclock2-getdeviceposition) · [Control de retardo de AEC3](https://webrtc.googlesource.com/src/+/lkgr/modules/audio_processing/aec3/render_delay_controller.h) · [Evaluación de dependencias](MICROPHONE_4F_4G_RESEARCH.md)
