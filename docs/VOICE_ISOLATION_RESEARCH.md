# Aislamiento de voz · 9F

**13 de diciembre de 2026 · Base `6ffc026` · 0 € adicionales.** Se eligió un filtro adaptativo propio para CPU, de clase A por coste y distribución. Está disponible para validación manual en desarrollo. Su calidad perceptiva sigue pendiente. La separación de personas y los motores neuronales quedan fuera del producto. Se conserva la reducción estacionaria de [9D](MICROPHONE_PROCESSING.md).

## F12 · rc.6B

Ensayo local `ConcurrentNoiseBenchmark`, mono a 48 kHz con dos segundos de fondo y otros dos con armónicos modulados a 180 Hz. La mejora compara el error cuadrático frente a la señal limpia con la potencia del ruido añadido. Un valor negativo indica degradación. La proyección de amplitud mide cuánto conserva de la señal sintética, sin acreditar inteligibilidad.

| Mezcla | Reducción convencional | Aislamiento | Proyección con aislamiento |
| --- | ---: | ---: | ---: |
| Teclado | −2,00 dB | +0,16 dB | 98,78 % |
| Ventilador | −0,80 dB | +0,60 dB | 92,94 % |
| Fondo variable | −1,16 dB | +0,01 dB | 98,24 % |

La cadena completa en Release procesó 1.000 paquetes estéreo de 10 ms a 48 kHz con p95 de 0,123 ms y cero asignaciones en el hilo medido. Se midió tiempo de cálculo, sin incluir dispositivos. La escasa mejora durante voz desaconseja más ajustes de los mismos filtros. Se conservan los modos experimentales actuales.

Para un futuro ensayo sin conexión se prioriza DeepFilterNet3. El [proyecto permite elegir MIT o Apache-2.0 para código y pesos del repositorio](https://github.com/Rikorose/DeepFilterNet#license). Quedan por validar el binario, dependencias transitivas, latencia y voz real autorizada. En RNNoise sigue sin acreditarse aquí la [redistribución de los pesos](https://github.com/xiph/rnnoise/issues/284). No se añadieron motores ni modelos.

## F12 · rc.6C · a8e725e

Se conservan el DSP convencional y las restricciones experimentales. Para integrar un motor se exige redistribución comercial acreditada del conjunto, ejecución local x64 y mejora demostrada con voz autorizada y ruido concurrente, midiendo también retardo y recursos. No hay binarios de inferencia ni modelos de estos candidatos en el proyecto. No se midieron motores externos ni inteligibilidad real.

1. **DeepFilterNet3**. El [código y los pesos del repositorio](https://github.com/Rikorose/DeepFilterNet#license) admiten uso comercial bajo MIT conservando licencia y copyright. La [API C v0.5.6](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/libDF/Cargo.toml) usa componentes de [tract](https://github.com/sonos/tract#license), cuyo trabajo original ofrece MIT o Apache-2.0. Falta autorizar la dependencia, fijar DLL y pesos por hash y revisar las licencias y avisos de cada componente realmente enlazado, incluido el runtime. Se detiene antes de incorporar dependencias.
2. **RNNoise v0.2**. El [código BSD](https://github.com/xiph/rnnoise/blob/v0.2/COPYING) admite distribución comercial conservando avisos y descargo y sin atribuir respaldo. La [consulta sobre el modelo externo](https://github.com/xiph/rnnoise/issues/284) sigue sin confirmar esos derechos para los pesos. Se detiene antes de compilar y auditar la DLL.

### F12 · DeepFilterNet3 v0.5.6 · base 8cd666e

**No se ejecutó ni se distribuyó el EXE.** Se conserva el DSP y la activación experimental existente. La revisión estática del 14/12/2026 sustituye el bloqueo anterior por falta de archivo.

| Comprobación | Resultado local |
| --- | --- |
| Origen | `artifacts/deepfilternet/deep-filter-0.5.6-x86_64-pc-windows-msvc.exe`, PE32+ AMD64 de 26.912.256 bytes. El referente de Zone.Identifier apunta a la [publicación v0.5.6, revisión 978576a](https://github.com/Rikorose/DeepFilterNet/releases/tag/v0.5.6), y el origen a release-assets.githubusercontent.com. Nombre y tamaño redondeado concuerdan con el [activo oficial](https://github.com/Rikorose/DeepFilterNet/releases/expanded_assets/v0.5.6). Estos metadatos son modificables. |
| Integridad | SHA-256 `75E11FA16445F560CB6B021521DDB89E89270D13B83089705D98776F58FD7915` idéntico al facilitado. Authenticode devuelve NotSigned. Falta contraste independiente del hash con el editor. |
| Pesos | El gzip incrustado desde el byte 15.300.936 (base cero, longitud 7.983.136) tiene SHA-256 `C94D91F70911001C946E0FABB4AA9ADC37045F45A03B56008CB0C8244CB63616`. Contiene enc.onnx, erb_dec.onnx, df_dec.onnx y config.ini de deepfilternet3. |
| Importaciones | ADVAPI32, KERNEL32, bcrypt, ntdll, VCRUNTIME140 y contratos UCRT de matemáticas, ejecución, E/S, configuración regional y memoria. VCRUNTIME140.dll x64 local 14.52.37025.0. Sin exportaciones ni tabla de carga diferida. No se empaquetó el runtime de C++. |
| Dependencias estáticas | 59 identificadores únicos de paquete y versión en rutas ASCII del EXE, entre ellos hound 3.5.0, rubato 0.14.1, realfft 3.3.0, rustfft 6.1.0, ndarray 0.15.6 y tract-onnx/core/pulse 0.19.16. Ni las cadenas ni [Cargo.lock](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/Cargo.lock) determinan por sí solos todo el código enlazado y sus avisos. |

**Licencias.** La [MIT de la versión](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/LICENSE-MIT) permite venta y redistribución del código conservando copyright y permiso. El [README etiquetado](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/README.md#license) menciona código y el [actual](https://github.com/Rikorose/DeepFilterNet#license) incluye expresamente pesos. Falta contrastar los bytes del modelo con el archivo cubierto y completar la auditoría transitiva.

**Flujo continuo.** El [programa de consola](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/libDF/src/bin/enhance_wav.rs#L118-L166) carga el WAV completo, reserva la salida y escribe al finalizar. Su bucle interno no proporciona un canal PCM bidireccional. El [motor](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/libDF/src/tract.rs#L291-L295) usa la mayor de las dos anticipaciones, ambas de dos saltos. Con la configuración incrustada, (960 − 480 + 2 × 480) / 48.000 equivale a 30 ms de retardo teórico antes de cómputo y transporte. No es latencia medida. El EXE no sirve para la cadena continua.

**Pasos para reanudar**

1. Desde un equipo con acceso a GitHub, descargar independientemente el activo oficial y el [modelo etiquetado](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/models/DeepFilterNet3_onnx.tar.gz). Comparar ambos mediante `Get-FileHash -Algorithm SHA256` con los valores anteriores. Conservar evidencia del origen y confirmar la licencia del modelo si hay diferencias.
2. Obtener del proveedor el inventario de componentes de la compilación x64 con versiones, características, licencias y avisos, o producir una compilación trazable desde fuente fijada. Verificar los términos de los componentes nativos antes de copiarlos.
3. Tras verificar procedencia y licencias, comparar WAV autorizados con ruido sintético frente al DSP. Para tiempo real se necesita una compilación x64 auditada de la [API C persistente](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/libDF/src/capi.rs), con estado conservado entre bloques. Medir calidad, retardo, p95/p99 frente al salto de 10 ms, CPU y RAM, y probar retorno al DSP ante fallo antes de habilitarla.

**Referencia actual.** Release, 50 pruebas dirigidas correctas. En la repetición aislada de FullChainBudgetAndSyntheticEndurance, convencional / aislamiento dieron p95 de 0,0949 / 0,1157 ms, CPU de 78,12 / 93,75 ms por 10 s y RAM residente final del proceso de 108,74 / 109,14 MiB. Se reprodujeron las mezclas sintéticas de rc.6B. Sin mediciones neuronales ni de voz real.

### Comparación local en Release

Ejecutar tras compilar con `dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~FullChainBudgetAndSyntheticEndurance --logger "console;verbosity=detailed"`. Dos casos consecutivos, mismos efectos adicionales, 200 paquetes de calentamiento y 1.000 de 10 ms a 48 kHz estéreo por caso. CPU acumulada y RAM residente del proceso de pruebas, sensibles al entorno. El p95 mide cálculo por paquete y excluye dispositivos. Ambos bucles asignaron 0 B en el hilo medido.

| Modo | p95 (ms) | CPU (ms) | RAM inicial → final (MiB) |
| --- | ---: | ---: | ---: |
| Convencional | 0,0838 | 78,12 | 108,62 → 108,46 |
| Aislamiento | 0,1144 | 93,75 | 108,81 → 108,82 |

Se reprodujeron las tres mezclas de rc.6B. La proyección convencional fue 83,85 % con teclado, 75,17 % con ventilador y 83,70 % con fondo variable. Con ruido solo, las variaciones de potencia convencional y con aislamiento fueron respectivamente −2,14 y −8,62 dB, −10,08 y −12,11 dB, −0,06 y −9,22 dB. La mejora con señal concurrente se limitó a 0,01–0,60 dB con aislamiento.

## Qué se intenta resolver

La reducción convencional estima el fondo por banda. Un detector de actividad vocal (VAD) estima cuándo podría haber habla y una puerta usa esa decisión para controlar el nivel. Un supresor neuronal aprende a estimar la voz o una máscara frente al ruido. Un separador genera varias señales a partir de hablantes solapados. Para elegir a una persona concreta hace falta además un criterio de selección, por ejemplo una referencia autorizada. Ni la actividad por energía de 9D ni la periodicidad de 9F acreditan identidad.

## Comparación y licencias

A indica viabilidad de distribución propietaria local a coste incremental cero. B exige resolver condiciones concretas. C queda descartada en el alcance actual. Las cifras externas describen referencias del autor o del archivo enlazado. Solo se midió el DSP propio en AudioControl. Los tamaños de descarga excluyen el resto del motor y no miden RAM.

| Alternativa | Capacidad, recursos y latencia | Distribución, seguridad y decisión |
| --- | --- | --- |
| **A · 9D y 9F** | CPU, mono o estéreo de 8 a 192 kHz. 9D funciona bien con fondo estable. 9F discrimina mejor varias perturbaciones en pausas sintéticas. Sin cola de salida. Dos vectores de 160 dobles para análisis y hasta 68 dobles temporales en pila. | Código propio y .NET actual, sin pesos, nuevas licencias ni proceso auxiliar. Integración y mantenimiento en C#. El modo de desarrollo permite comparar ambos. |
| **B · RNNoise v0.2** | Supresión neuronal con análisis de tono y bandas, atractiva para CPU x64. [480 muestras y ventana de 960](https://raw.githubusercontent.com/xiph/rnnoise/v0.2/src/denoise.h) a 48 kHz mono. Paso de 10 ms y ventana de 20 ms. Confirmar retardo efectivo, remuestreo y estado por canal. Huella prevista inferior a un motor general de inferencia. | [Código BSD-3-Clause](https://raw.githubusercontent.com/xiph/rnnoise/v0.2/COPYING) con avisos, descargo y no respaldo. La [consulta sobre los pesos de Xiph](https://github.com/xiph/rnnoise/issues/284) sigue sin aclarar la redistribución comercial de `0b50c45`. El [hash documentado en 4G](MICROPHONE_4F_4G_RESEARCH.md) identifica el archivo, sin conceder derechos. Faltan DLL propia verificable, CRT, ABI y revisión SIMD. |
| **B · DeepFilterNet3** | Primera opción para un ensayo neuronal futuro de ruido concurrente. [Modelo ONNX de 7,61 MB](https://github.com/Rikorose/DeepFilterNet/blob/main/models/DeepFilterNet3_onnx.tar.gz) y [variante LL de 34,7 MB](https://github.com/Rikorose/DeepFilterNet/blob/main/models/DeepFilterNet3_ll_onnx.tar.gz). El [artículo](https://www.isca-archive.org/interspeech_2023/schroter23b_interspeech.pdf) informa un factor de tiempo real de 0,19 en un hilo de portátil y 40 ms con anticipación en su configuración. Medir cada variante y su memoria de tensores en Windows. | El [proyecto](https://github.com/Rikorose/DeepFilterNet#license) ofrece MIT o Apache-2.0 para código y pesos del repositorio. Con MIT conservar copyright y licencia. La [API C v0.5.6](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/libDF/Cargo.toml) arrastra Rust, tract, ONNX, ndarray y transformaciones. Falta fijar e inspeccionar el archivo, compilar y auditar componentes transitivos y recursos de inferencia. |
| **B · Windows Studio Effects, Voice Focus** | Filtrado de Microsoft para micrófono integrado en equipos compatibles. Descarga trabajo de CPU y GPU. Sin tamaño adicional para la aplicación si ya existe. Retardo, disponibilidad y RAM dependen del equipo. | [Microsoft exige NPU compatible y controlador del fabricante](https://learn.microsoft.com/en-us/windows/apps/develop/windows-integration/studio-effects). No se redistribuyen componentes de Windows. Registrar si ya está activo para evitar doble filtrado. Sin activarlo, instalarlo o cambiar ajustes globales. |
| **B · Silero VAD** | [VAD de 8/16 kHz](https://github.com/snakers4/silero-vad), unos 2 MB para JIT y menos de 1 ms por fragmento de más de 30 ms según el proyecto. Podría mejorar la puerta. No entrega audio limpio. | [MIT](https://github.com/snakers4/silero-vad/blob/master/LICENSE). Verificar checkpoint y conversión. [ONNX Runtime](https://github.com/microsoft/onnxruntime/blob/main/LICENSE) añade código nativo MIT, [avisos de terceros](https://github.com/microsoft/onnxruntime/blob/main/ThirdPartyNotices.txt), memoria y mantenimiento. Sin justificar para esta única función. |
| **B · REAL-TSE / WeSep** | Extracción causal condicionada por una referencia. Potencial para voces solapadas. Falta demostrar tiempo real, tamaño y memoria en CPU Windows. | [Apache-2.0 para las partes y parámetros indicados por el autor](https://github.com/REAL-TSE/wesep-real-tse#2-download-pretrained-model), con excepciones para pesos ajenos. Faltan inventario, licencias del codificador y decisión sobre privacidad del enrolamiento. Sin crear huellas vocales. |
| **C · SepFormer WSJ0-2Mix** | [Separa dos fuentes mono a 8 kHz por archivo](https://huggingface.co/speechbrain/sepformer-wsj02mix). [113 MB](https://huggingface.co/speechbrain/sepformer-wsj02mix/tree/main) más SpeechBrain y PyTorch. Alta carga y memoria relativa. Sin causalidad ni límite de retardo acreditados para esta ruta. | Apache-2.0 según ficha. Faltarían avisos y auditoría del runtime. No selecciona automáticamente al hablante deseado. Inadecuado para este flujo. |

El uso obligatorio de GPU específica, el procesamiento en la nube y los servicios de pago son C. No se justifica añadir copias, sesiones de inferencia ni controladores para acelerar el filtro actual. Una futura variante GPU o NPU requeriría demostrar ahorro sostenido frente a CPU, incluyendo transferencias y carga concurrente, y mantener la ruta CPU.

Antes de habilitar un motor externo hacen falta revisión del origen y versión, SHA-256 contrastado, licencias del código y de cada peso, inventario de binarios y dependencias transitivas realmente enlazadas, avisos de redistribución, vulnerabilidades, pruebas de carga local sin red ni telemetría y límites de memoria y tiempo. Evitar rutas de carga arbitrarias. Repetir el análisis para cada actualización. [Antecedentes de micrófono](MICROPHONE_RESEARCH.md) · [Extracción de voz objetivo](MICROPHONE_4F_4G_RESEARCH.md)

## Implementación y límites

- Una instantánea por paquete selecciona paso directo, reducción estacionaria o aislamiento. Si un perfil contiene ambas opciones, prevalece el aislamiento. La ausencia de campos nuevos mantiene 9F apagado. Solo se guardan ajustes por orden explícita.
- Tras el paso alto, ambos reductores comparten la separación de tres bandas y la estimación de fondo. En 9F se analiza la banda media del canal más energético, sin mezclar los canales de salida. Se promedian grupos de muestras para analizar a unos 4 kHz. Cada 20 valores se compara una ventana de 72 con versiones anteriores para buscar periodicidad de aproximadamente 75 a 420 Hz. Se ponderan energía, simetría de medio período y predominio de graves o agudos para reducir falsas aperturas.
- Un detector rápido protege comienzos antes de completar la ventana. La protección se mantiene unos 85 ms tras detectar estructura armónica. Se limita la reducción en señales periódicas limpias y se conserva cuando el fondo estimado domina las bandas exteriores. Ataque de atenuación de 50 ms, recuperación de 2 ms y ajuste de intensidad de 20 ms. El valor inicial del 80 % permite hasta unos 12,1 dB de atenuación uniforme. Al desactivar el último efecto de aislamiento la mezcla residual decae hasta paso directo en menos de 185 ms.
- La puerta y el VAD de energía siguen siendo opcionales. La ganancia automática evita reforzar pausas sin protección armónica. Se conservan ganancia manual, compresión y techo final. El diagnóstico muestra correlación normalizada y atenuación de la banda media al final del paquete. Estos valores no cuantifican inteligibilidad.
- La salida se calcula en la misma trama, sin esperar muestras futuras. El historial de análisis ocupa 2.560 B de datos por cadena y no se reproduce. Se limpia en silencio declarado, cambio de modo, discontinuidad, descarte y liberación. Las entradas no finitas se sanean antes del filtro. Un error del trabajador detiene la captura y permite volver a 9D con reinicio manual. No se habilita el transporte de 9E.
- Una nota musical, otro interlocutor o un motor armónico pueden pasar. Susurros, consonantes largas, voces débiles y ataques muy breves pueden atenuarse. La reducción convencional puede ser preferible con fondo estacionario concurrente. La salida solo llega a los medidores internos.

## Evidencia sintética reproducible

No se encontraron grabaciones con licencia acreditada en el repositorio. Las señales deterministas se generan en memoria. No se usaron micrófonos físicos. Cierre en Release con 552 pruebas superadas, 19 nuevas frente a 533, cero fallos, omisiones, advertencias o errores. `scripts/validar.ps1` tardó 48,8 s.

En mono a 48 kHz, sin puerta ni otras etapas opcionales, se compararon los dos últimos segundos de cuatro a intensidad del 80 %. Cambio de potencia en dB respecto de la entrada, con cada ruido por separado.

| Ruido simulado | 9D | 9F |
| --- | ---: | ---: |
| Blanco constante | −8,76 | −12,11 |
| Ventilador de 120 y 240 Hz con ruido | −8,87 | −12,11 |
| Pulsaciones con decaimiento | −2,54 | −8,62 |
| Impulsos aislados | −2,24 | −11,23 |
| Fondo de amplitud variable | −0,06 | −9,22 |

Con armónicos modulados y ruido blanco simultáneo, la relación señal/error inicial fue 5,07 dB. La mejora fue **4,01 dB en 9F y 4,45 dB en 9D**. Se computó el error cuadrático contra la señal limpia conocida, incluido el ataque. 9F conservó el 97,35 % de la amplitud proyectada. En otra prueba de tres segundos de armónicos limpios, el error RMS normalizado fue 2,23 %. Estas cifras no equivalen a distorsión armónica total ni calidad acústica real.

En cinco combinaciones de 8 a 192 kHz con armónicos de 100 a 310 Hz, ruido más débil y estéreo en contrafase, 9F conservó del 81,36 al 89,79 % de la proyección en los primeros 25 ms y del 99,31 al 99,96 % después. También se ensayaron un canal silencioso, cola sin periodicidad, silencios declarados, entradas anómalas, cambios en vivo, perfiles y recuperación.

**Coste en Release.** Con 200 paquetes de calentamiento y toda la cadena activa se procesaron 180.000 paquetes estéreo de 10 ms a 48 kHz, con pausas declaradas. Son 30 min de señal acelerada. Tiempo de pared 6.990,18 ms, CPU del proceso de pruebas 7.156,25 ms, memoria privada 64,18 → 65,60 MiB, cero bytes asignados en el hilo medido, cero descartes y discontinuidades. Por paquete, p50 de 0,0379 ms, p95 de 0,0487 ms, p99 de 0,0854 ms y máximo de 2,9215 ms. El proceso incluye el arnés de prueba y su vector de tiempos. No se mide espera de WASAPI ni se demuestra estabilidad de hardware durante 30 min reales.

```powershell
dotnet test AudioControl.slnx -c Release --no-build --no-restore --filter "FullyQualifiedName~MicrophoneVoiceIsolationTests" --logger "console;verbosity=detailed"
$env:AUDIOCONTROL_9F_STRESS = '1'
try {
    dotnet test AudioControl.slnx -c Release --no-build --no-restore --filter "FullyQualifiedName~FullChainBudgetAndSyntheticEndurance" --logger "console;verbosity=detailed"
} finally { Remove-Item Env:AUDIOCONTROL_9F_STRESS }
```

El ZIP de verificación de 9F ocupa 63.714.264 B, 3.619 B más que el ZIP local de 9E. Se verificaron manifiesto, SHA-256, instalación temporal, actualización conservando preferencias y bloqueo de los argumentos experimentales. Sin modelos ni auxiliares de prueba. [Campaña pendiente](RELEASE_VALIDATION.md) · [Protocolo físico D6](MICROPHONE_CAPTURE.md#validación-física-conjunta-4a4d)
