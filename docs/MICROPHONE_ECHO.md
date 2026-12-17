# Referencia experimental de cancelación de eco · 4E

## F13 · base 60dc92a · edición experimental local

**Uso local, sin ZIP.** El control «Reducir el eco de los altavoces» solo aparece en validación con F13 instalado. Está desactivado por defecto. Guardar o cargar el ajuste en un perfil no inicia el micrófono. Durante una captura solicitada por el usuario, activar el ajuste toma la referencia local de la salida multimedia predeterminada. Se aplica antes de F12 en la cadena de medición, sin salida virtual ni escritura del audio en disco.

El backend WASAPI conserva la posición y la [marca QPC de GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer) en unidades de 100 ns cuando son válidas. Un hilo independiente abre el loopback mediante `WindowsDuplicationBackend.OpenCapture`, revisa la salida cada segundo y entrega hasta ocho paquetes por una cola acotada. El cambio de salida renueva la cola. La entrada mono a 48 kHz se agrupa en bloques de 480 muestras. Una frecuencia o número de canales de entrada incompatible deja intacta la cadena previa.

### Prueba de la aplicación con procesos aislados

La aplicación exige la DLL dinámica descrita en «Empaquetado de validación». La primera medición y los ensayos históricos siguientes corresponden a la DLL estática.

Ejecutar `powershell -NoProfile -File .\scripts\probar-aec3.ps1` con los artefactos indicados abajo, la restauración de Release y la de validación autocontenida win-x64 ya disponibles. Reutiliza el binario nativo y comprueba los hashes. El host local se genera en `artifacts/f13-native/isolated`. No genera un paquete distribuible.

El trabajador de F13 verifica la DLL bajo bloqueo de lectura y recibe audio por tuberías privadas. Un salto de secuencia reinicia AEC3. El supervisor limita arranque a 5 s e intercambio a 250 ms, con hasta tres fallos antes de quedarse en NLMS. La captura nunca espera una respuesta. Si falta referencia válida se conserva la entrada con el mismo retardo. El ensamblado de bloques añade 10 ms a los 29 ms del banco, para 39 ms antes de F12.

Con 1.340 bloques de 10 ms, entrada en paquetes de 240 muestras, deriva +500 ppm, voz 1221 y F12 automático, se midieron 5.232 muestras por correlación (109 ms), ERLE de 44,23 dB, 21,02 dB durante doble voz y 95,80 % de proyección. Procesamiento del hilo de captura p99 de 0,876 ms y máximo de 9,032 ms. Cero descartes antes de terminar el proceso de F13 en el bloque 1.070. Se descartaron 20 solicitudes durante la recuperación y la ruta híbrida volvió en 760 ms. Son medidas de software con relojes simulados y procesos reales. No miden latencia física ni garantizan plazos en otros equipos.

Cada lectura consume como máximo un paquete. El adaptador drena hasta ocho por llamada. La captura de entrada se entrega ya decodificada en bloques mono de 480 muestras. Una salida mono o estéreo a 48 kHz, sin remuestreo entre tasas nominales distintas. Se reutilizan la conversión PCM y dos estimadores de duplicación. Cada reloj tiene su origen. Se proyecta el inicio de captura sobre la posición de reproducción usando QPC y se corrige la razón de relojes con un límite de ±1.000 ppm. Un salto de época, marca inválida, pérdida de dispositivo, cambio de instancia de salida o cambio del número de sesión de entrada descarta el estado previo. El llamador debe incrementar la sesión al reabrir el micrófono.

La búsqueda de correlación normalizada entre 0 y 250 ms se reparte en doce llamadas. Dos barridos concordantes permiten fijar el retardo sin entregárselo al algoritmo. Se reserva margen causal de ocho muestras para el FIR NLMS de 96 coeficientes. La adaptación se congela con doble voz. Durante la adquisición de relojes (al menos cuatro segundos), sin referencia válida o sin un primer pico inequívoco se conserva la entrada. El procesamiento no espera datos ni asigna memoria en el bucle medido.

### Resultados NLMS en Release

Referencia sintética estéreo, eco de tres caminos, ruido de sensor, voz cercana armónica durante un segundo y cambio de retardo de 2.357 a 4.183 muestras. La atenuación se mide en ventanas estables. El p99 incluye lectura simulada, conversión, sincronización y filtro, sin dispositivos. La proyección de amplitud no mide inteligibilidad.

| Deriva | Fluctuación QPC | ERLE | Doble voz | Proyección | p99 por 10 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| +500 ppm | 0 | 41,17 dB | 41,24 dB | 100,00 % | 1,189 ms |
| −500 ppm | 0 | 41,20 dB | 41,04 dB | 100,00 % | 0,838 ms |
| +500 ppm | ±50 µs | 33,45 dB | 32,92 dB | 100,00 % | 1,584 ms |

La nueva demora se identificó en 320–330 ms. A los 390 ms se completaron cinco bloques consecutivos por encima de 20 dB de atenuación. Durante la transición puede quedar eco. El tono periódico ambiguo no adquirió retardo. Se probaron errores de fecha, saltos, silencio, desconexión y sustitución de ambos dispositivos simulados. Falta validar la sincronización con relojes físicos, salas reales y múltiples salidas.

### AEC3 x64 en el proceso de pruebas

El puente C crea y libera una instancia persistente de EchoCanceller3. Procesa referencia y captura mono float a 48 kHz en bloques de 10 ms. La referencia compensa el retardo estimado salvo un máximo de 20 ms que se comunica a AEC3. En paralelo lógico se conserva NLMS, con menor paso tras la convergencia. La cola acotada descarta respuestas tardías. Se reservan 20 ms para la respuesta y 432 muestras para alinear NLMS con la salida multibanda. El coste algorítmico es de 29 ms antes de F12.

Con tres voces LibriSpeech (1089, 121 y 1221), cuatro segundos por voz, eco sintético y deriva de ±500 ppm, AEC3 solo conservó el 33,32–62,56 % de la proyección en doble voz. Se descarta su uso directo. El selector mantiene NLMS durante el arranque, la doble voz y la ausencia de respuesta.

| Ruta | ERLE estable | Reducción en doble voz | Proyección de voz |
| --- | ---: | ---: | ---: |
| Híbrida | 38,04–38,23 dB | 29,91–39,32 dB | 99,97–100 % |
| Híbrida + F12 neuronal | 44,04–44,23 dB | 22,60–34,27 dB | 98,16–99,87 % |
| Híbrida + F12 automático | 44,04–44,23 dB | 20,88–29,72 dB | 95,73–99,32 % |

El p99 máximo por bloque fue 0,097 ms en la llamada nativa y 1,220 ms incluyendo sincronización y NLMS, antes de F12. Tras el salto de retardo, AEC3 alcanzó 20 dB en una ventana de 50 ms a los 300–310 ms. El ensayo atiende la cola secuencialmente y evalúa la sobrecarga por separado. La prueba de aplicación anterior complementa esta simulación. Queda pendiente la validación física.

### Reproducción histórica sin red · /MT solo para comparación

Usar el árbol GN ya compilado en `artifacts/webrtc-f13/src/out/F13`, revisión `51573ecb3b6931033eba8bfeea87ac460c9dbd64`, con sus herramientas originales. Ejecutar en una sesión PowerShell nueva desde la raíz. Se requieren los tres WAV mono PCM16 a 48 kHz en `artifacts/deepfilternet/librispeech` y la DLL F12 mínima validada. El hash corresponde a la DLL local revisada. Si cambia, revisar el enlace antes de autorizar su ejecución.

```powershell
.\scripts\compilar-aec3.ps1
dotnet build AudioControl.slnx -c Release --no-restore
if ($LASTEXITCODE) { throw 'Release' }
$env:AUDIOCONTROL_F12_MINIMAL = '1'
$env:AUDIOCONTROL_F13_SHA256 = 'BBD85FA4E52BB5E2ECB7D12FFF94C2B5ED2B068F39641CBC4E7A826CFAA46F70'
dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~F13NativeOffline --logger 'console;verbosity=detailed'
```

### Auditoría del enlace original /MT

Se reutilizaron 134 objetos y se compilaron seis auxiliares y el puente. En `artifacts/f13-native`, contrastar `link.log` y `objects.csv` (objetos leídos y SHA256) con `aec3.map` (símbolos conservados), `build.json` y `notices`. El inventario conservador comprende 107 objetos WebRTC (BSD de tres cláusulas, concesión condicionada en PATENTS), 20 libc++ (Apache-2.0 con excepciones LLVM), 11 Abseil (Apache-2.0), dos Ooura (permite uso comercial) y el puente propio. Conservar licencias, atribuciones y avisos. Sin pesos externos. Importaciones identificadas en el mapa de KERNEL32, USER32 y WINMM.

El enlace original usa Clang CL y LLD con /MT, MSVC 14.44.35207 de Visual Studio Community 2022 y Windows SDK 10.0.28000.0. El registro y el mapa confirman código de libcmt, libvcruntime y libucrt. La [lista de redistribución de Microsoft](https://learn.microsoft.com/en-us/visualstudio/releases/2022/redistribution) cubre los archivos enumerados y no acredita expresamente esta incorporación estática. El apartado «Distributable Code» de `Windows Kits/10/Licenses/10.0.28000.0/sdk_license.rtf` limita la distribución de bibliotecas .lib autorizadas al resultado del enlace. Esa condición por sí sola no concede derechos sobre cualquier .lib. No se autoriza empaquetar el binario /MT.

### Empaquetado de validación · /MD

[Microsoft exige la misma opción de runtime en todos los módulos](https://learn.microsoft.com/en-us/cpp/build/reference/md-mt-ld-use-run-time-library?view=msvc-170). Se recompilan exclusivamente los 141 objetos de `scripts/f13/closure.txt` con /MD, sin alterar out/F13. Ninja reutiliza después los objetos vigentes. Se necesitan el árbol anterior, VS 2022 Community con dumpbin x64 de esa versión y los paquetes bloqueados del proyecto.

```powershell
.\scripts\compilar-aec3-md.ps1
.\scripts\probar-aec3.ps1
# Solo tras confirmar la licencia del titular. Omitir -F12 para F13 solo.
.\scripts\empaquetar.ps1 -ValidacionExperimental -F12 -F13
```

La única DLL admitida en la aplicación y el paquete tiene SHA256 `9D84CB34868004C19B5579A4007EBFC3540A6117A93A1293051AF5C4DC2C087F`. En `artifacts/f13-md`, comprobar md.ninja, objects.csv, link.log, aec3.map e imports.txt. La traza lee msvcrt.lib, vcruntime.lib y ucrt.lib. El mapa conserva código de arranque y soporte de MSVC, incluido softmemtag.obj, [normal también con enlace dinámico](https://learn.microsoft.com/en-us/cpp/c-runtime-library/crt-library-features?view=msvc-170). No hay miembros de las tres bibliotecas /MT. Las directivas disallowlib las excluyen. La DLL importa KERNEL32, USER32, WINMM, VCRUNTIME140 y seis API de UCRT. Depende de Windows 11 y del [runtime x64 v14 instalado, de versión igual o posterior](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170). F13 no redistribuye los binarios independientes del CRT.

La [licencia Community 2022](https://visualstudio.microsoft.com/license-terms/vs2022-ga-community/) es la pertinente para la instalación identificada. [Microsoft admite uso individual para aplicaciones propias incluso de pago](https://visualstudio.microsoft.com/vs/community/). Las organizaciones tienen condiciones específicas. La instalación no prueba la elegibilidad del distribuidor. Pendiente de confirmación por el titular. No se ha podido leer el contrato DOCX remoto íntegro. No se ha emitido ZIP.

El empaquetado verifica la DLL y los avisos de WebRTC, Ooura, Abseil, LLVM y spl_sqrt_floor, incluidas las cabeceras detectadas por Ninja. El instalador comprueba el manifiesto sin instalar. Después se ejecuta una trama sintética del trabajador extraído. La prueba local en directorio verificó 285 archivos, rechazo de una DLL alterada y 480 muestras finitas. Con /MD y F12 automático se midieron 109 ms, 44,23 dB de ERLE, 21,02 dB en doble voz y 95,80 % de proyección. El p99 fue 1,340 ms, con un bloque de 1.340 sobre 10 ms (11,697 ms).

## Contrato y alcance de 4E

- **Referencia y alineación.** El llamador entrega paquetes mono de reproducción con posición de trama y proporciona la posición de reproducción correspondiente al comienzo de cada paquete de captura, la razón entre ambos relojes y el retardo estimado. El núcleo compensa el retardo de hasta 250 ms e interpola posiciones fraccionarias para corregir diferencias de ±1.000 ppm alrededor de la misma tasa nominal. El retardo y la razón son entradas del ensayo. La convergencia con estimaciones derivadas de dispositivos queda pendiente.
- **Adaptación.** FIR causal adaptativo NLMS de hasta 256 coeficientes. El detector de conversación simultánea usa potencias suavizadas, congela la adaptación y conserva la sustracción de la estimación anterior durante ese intervalo. Los límites de norma, predicción y finitud protegen frente a divergencias y datos inválidos. Si falta referencia, la salida conserva la captura finita y el filtro se reinicia según el estado de la discontinuidad.
- **Ciclo de vida.** Un solo propietario alimenta y procesa los paquetes de forma serial. Un cambio de endpoint requiere `Reset()` para abrir una nueva época. Los saltos de reproducción, captura o alineación invalidan el estado anterior. El arreglo de referencia y el estado adaptativo se borran al reiniciar toda la época.
- **Límites.** De 8 a 48 kHz, paquetes de hasta 1.024 tramas y hasta medio segundo de referencia. Los tres arreglos del prototipo suman como máximo 100.104 bytes, excluyendo cabeceras, estado fijo y búferes del llamador. El coste por trama adaptada crece linealmente con el número de coeficientes. A 48 kHz, 256 coeficientes cubrirían unos 5,33 ms de respuesta residual, además del retardo compensado.
- **Privacidad.** La referencia se mantiene en un anillo de capacidad fija, sin archivos, PCM persistente, servicios externos ni diagnóstico de señal. El filtro expone contadores de tramas procesadas, en paso directo y con conversación simultánea estimada.

## Revisión de 9D

Se conserva la referencia de 4E en simulación. La posición de captura usada para detectar saltos en 9D no proporciona el flujo de reproducción ni su relación temporal con la entrada. La referencia sintética sigue dependiendo del retardo aportado y puede empeorar el residuo si está mal alineada. Se mantienen los ensayos de desalineación, doble voz y reinicio. No se conecta la salida del procesador a altavoces ni se incorpora escucha, captura de referencia real o cancelación en vivo.

## F13 · rc.6B

`SyntheticClockAlignmentBenchmark` alimenta dos estimadores de duplicación con orígenes distintos y cuatro segundos de marcas QPC sintéticas ideales. Con deriva de +500 ppm, ruido de sensor y retardo conocido de 734 tramas a 16 kHz, la reducción de eco (ERLE) pasó de −1,48 a 42,58 dB al usar la razón estimada. En la prueba separada con 25 ms de error de retardo fue −1,20 dB. El ensayo de 256 coeficientes procesó tres segundos a 48 kHz en 471 ms, sin asignaciones en el bucle.

El backend de duplicación conserva marcas de tiempo. En rc.6B el de micrófono descartaba la [marca QPC de GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer). Faltan una referencia real de cada salida, la correspondencia de épocas y una estimación validada del retardo acústico. Se mantiene la AEC desconectada. La [licencia de WebRTC](https://webrtc.googlesource.com/src/+/refs/heads/main/LICENSE) permite redistribuir con condiciones, con [patentes de alcance limitado](https://webrtc.googlesource.com/src/+/refs/heads/main/PATENTS). La revisión comercial del binario y de sus dependencias sigue pendiente. No se integra AEC3 ni se inicia captura adicional.

## F13 · rc.6C · a8e725e

La [API de WebRTC](https://webrtc.googlesource.com/src/+/refs/heads/main/api/audio/audio_processing.h) recibe PCM en bloques de unos 10 ms. Se necesita alimentar ProcessReverseStream con la reproducción, relacionarla con la captura y comunicar el retardo mediante set_stream_delay_ms antes de ProcessStream. En rc.6C WindowsMicrophoneBackend seguía descartando QPC y carece de ese flujo sincronizado. Se detiene AEC3 sin activar captura adicional.

La licencia BSD indicada arriba cubre el código WebRTC. El [grafo de AEC3](https://webrtc.googlesource.com/src/+/refs/heads/main/modules/audio_processing/aec3/BUILD.gn) incluye [Abseil bajo Apache-2.0](https://github.com/abseil/abseil-cpp/blob/master/LICENSE) y FFT Ooura. Quedan pendientes los avisos y licencias del grafo exacto, incluida Ooura, y de cualquier recurso adicional del binario seleccionado. No se seleccionaron pesos externos ni se autorizó redistribución del conjunto.

En SyntheticClockAlignmentBenchmark, con la misma deriva corregida de +500 ppm de rc.6B, el prototipo **NLMS** obtuvo 42,58 dB de ERLE con el retardo exacto, 38,51 dB al subestimarlo 1 ms y −0,73 dB al sobreestimarlo 1 ms. El filtro causal puede añadir retardo pero no anticipar muestras. La regresión comprueba esa asimetría. Estos valores solo caracterizan la simulación local.

## Decisión anterior de integración

Para una futura referencia autorizada, observar las posiciones de ambos flujos respecto a QPC, extrapolarlas a una época común, medir el retardo efectivo y ajustar la razón lentamente. La referencia debe representar la señal que llega a cada salida, incluidos ganancia, buffers y retardo. Las fuentes múltiples con relojes y colas independientes requieren una respuesta y una referencia por camino o una combinación calibrada. Los ensayos de 4E cubren un camino lineal y un dispositivo simulado. Falta instrumentar la estimación de relojes y el retardo real y comprobar eco reverberante, saturación, doble voz difícil, referencia imprecisa y varias salidas.

El prototipo sirve para verificar alineación, adaptación y recuperación. AEC3 sigue como opción externa para evaluar procesamiento multibanda, estimación de retardo, control de deriva y supresión de eco residual. La comparación deberá utilizar el mismo conjunto de señales y mediciones. [Posición de dispositivo y QPC](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclock2-getdeviceposition) · [Control de retardo de AEC3](https://webrtc.googlesource.com/src/+/lkgr/modules/audio_processing/aec3/render_delay_controller.h) · [Evaluación de dependencias](MICROPHONE_4F_4G_RESEARCH.md)
