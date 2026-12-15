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

**Licencias.** La [MIT de la versión](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/LICENSE-MIT) permite venta y redistribución del código conservando copyright y permiso. El [README etiquetado](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/README.md#license) menciona código y el [actual](https://github.com/Rikorose/DeepFilterNet#license) incluye expresamente pesos. El contraste posterior de los pesos se recoge en el apartado de la API C.

**Flujo continuo.** El [programa de consola](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/libDF/src/bin/enhance_wav.rs#L118-L166) carga el WAV completo, reserva la salida y escribe al finalizar. Su bucle interno no proporciona un canal PCM bidireccional. El [motor](https://github.com/Rikorose/DeepFilterNet/blob/v0.5.6/libDF/src/tract.rs#L291-L295) usa la mayor de las dos anticipaciones, ambas de dos saltos. Con la configuración incrustada, (960 − 480 + 2 × 480) / 48.000 equivale a 30 ms de retardo teórico antes de cómputo y transporte. No es latencia medida. El EXE no sirve para la cadena continua.

### F12 · API C nativa · base 550333b

#### Dictamen vigente · integración experimental F12

Solo en el ZIP de validación F12, con activación explícita de micrófono. El modo convencional sigue siendo el predeterminado. Neuronal mantiene DeepFilterNet3 a 6 dB con mezcla adaptativa. Automático estima la energía de ruido de banda ancha a partir de las muestras recibidas, entra en ruta neuronal con relación potencia total/fondo inferior a 7 y vuelve al DSP a partir de 15. Suaviza el cambio en diez bloques. En ambiente limpio aplica DSP con ganancia limitada según la energía residual. La inferencia sigue activa en segundo plano en automático para conservar contexto. Esta preferencia por DSP no implica ahorro de CPU.

Los perfiles guardan el modo. Activar aislamiento de voz o desactivar reducción restablece convencional. Solo se procesa mono a 48 kHz con F12. Otros formatos conservan DSP. El indicador ES/EN distingue respaldo, ruta neuronal, DSP y formato no admitido. Se miden niveles en la cadena local sin salida virtual.

| LibriSpeech | Mejora auto / aislamiento a 5 dB | A 15 dB | Proyección auto a 5 / 15 dB | Bloques DSP a 15 dB |
| --- | ---: | ---: | ---: | ---: |
| 1089 | +3,65 / +1,19 dB | +1,57 / +0,46 dB | 91,67 / 97,52 % | 88,4 % |
| 121 | +3,88 / +1,65 dB | +1,89 / +1,04 dB | 92,77 / 97,75 % | 83,7 % |
| 1221 | +4,13 / +0,84 dB | +0,29 / −0,81 dB | 94,65 / 94,52 % | 91,2 % |

Con la grabación original la mejora fue +4,21 y +1,45 dB. Prueba directa de selección con intensidad DSP 80 %, sin preámbulo de ruido, retardo nativo 30 ms y p99 máximo de cálculo 0,733 ms. Pasaron los mínimos y la comparación individual en los seis escenarios independientes. La ruta neuronal manual conserva los resultados y limitaciones del ensayo anterior. Estos datos no acreditan calidad perceptiva ni generalización a otros fondos.

El auxiliar de la edición experimental valida SHA-256 antes de aceptar audio. El mezclador recibe tramas por dos colas de cuatro elementos. El retardo es de 70 ms (entrada 10, modelo 30, transporte y fundido 30). Se conserva esa alineación al volver a convencional hasta desactivar el efecto o reiniciar la cadena. Al faltar respuestas se entrega DSP y tras tres fallos consecutivos se interrumpen los reintentos. La prueba del ZIP con cierre forzado obtuvo 204 bloques de ruta adaptativa, 189 de respaldo y siete en transición. Se descartaron 170 solicitudes sin perder salidas. p99 del mezclador 0,053 ms. También se ensayaron los tres modos en la cadena empaquetada y se rechazaron DLL y pesos alterados por separado. Sin captura física.

Con los artefactos auditados y los registros originales disponibles, usar desde la raíz los siguientes comandos. Para volver a medir con los WAV existentes sustituir `-SoloResultados -Automatico` por `-MedirAutomatico`. El ZIP incluye solo el motor, pesos y avisos necesarios además de la distribución experimental. Requiere VCRUNTIME140 x64 instalado. La restauración bloqueada produjo NU1900 por falta de conexión a NuGet. No cambiaron las dependencias.

```powershell
dotnet build AudioControl.slnx -c Release --no-restore
.\scripts\validar-voces-f12.ps1 -SoloResultados -Automatico
.\scripts\empaquetar.ps1 -ValidacionExperimental -F12
.\scripts\validar-paquete-f12.ps1 -Zip .\artifacts\distribution\AudioControl-1.0.0-validation-F12-win-x64.zip -Sha256 A90174FEBD50D601C602760CB98667F7E2D922A89F852AB78D526F8C33919E16
```

El hash corresponde a la entrega ensayada. Para otra compilación se debe contrastar su propia huella.

#### Antecedentes · calibración progresiva y recuperación

**Resultado anterior del modo neuronal sin selector.** Las seis mezclas de LibriSpeech cumplen los mínimos de regresión. Para decidir la integración se aplicó la misma comparación con aislamiento que a `voz.wav`, por hablante y nivel. F12 gana en los tres casos a 5 dB y uno de tres a 15 dB. En este último nivel, la media de mejora (+0,38 frente a +0,23 dB) incluye una pérdida del aislamiento con 1221 y oculta dos resultados desfavorables a F12. El DSP y los perfiles actuales siguen intactos. Sin controles nuevos, distribución ni ZIP.

| Hablante | 5 dB F12 / aislamiento | 15 dB F12 / aislamiento | Proyección F12 a 5 / 15 dB | p99 F12 a 5 / 15 dB |
| --- | ---: | ---: | ---: | ---: |
| 1089 | +3,58 / +1,19 dB | +0,42 / +0,46 dB | 91,97 / 99,89 % | 0,6602 / 0,4887 ms |
| 121 | +3,76 / +1,65 dB | +0,48 / +1,04 dB | 93,30 / 99,79 % | 0,6498 / 0,4869 ms |
| 1221 | +4,13 / +0,84 dB | +0,23 / −0,81 dB | 94,65 / 99,73 % | 0,6929 / 0,6559 ms |

La correlación confirmó 1.440 muestras de retardo en las seis mezclas. La proyección mide la componente alineada con la señal de referencia, no la inteligibilidad. F12 consumió 1.109–1.641 ms de CPU por 41 s frente a 63–125 ms del aislamiento. RAM del proceso con F12 de 157–187 MiB. El siguiente objetivo es evitar la pérdida de mejora con habla poco contaminada, especialmente en 121.

Para evaluar los registros existentes sin ejecutar la DLL, FFmpeg ni las pruebas, usar `powershell -NoProfile -File .\scripts\validar-voces-f12.ps1 -SoloResultados`. El comando devuelve un error si faltan resultados, fallan mínimos o alguna diferencia frente al aislamiento no es positiva. Los registros históricos no incluyen hashes de DLL y WAV. El script los registra en nuevas mediciones.

Los SHA-256 de la DLL y los pesos locales coinciden con los ensayados. El bloqueo coincide con el de la auditoría mínima y se conservan los avisos de los 137 paquetes. Una entrega futura debe acompañar el código y los pesos con sus avisos, las modificaciones, licencias de terceros y biblioteca estándar Rust. Se mantiene VCRUNTIME140 como requisito instalado. FFmpeg, las grabaciones y los registros quedan fuera del producto.

La ruta mínima estima el ruido de banda ancha con la energía suavizada de las segundas diferencias, limita los transitorios y aumenta gradualmente la mezcla. El cálculo usa solo el audio recibido. El arnés recorta al primer bloque audible y coloca la cola de ruido al final. Verifica los primeros 200 ms contra la entrada retardada muestra a muestra, el retardo por correlación, proyección global ≥90 %, mejora positiva y p99 inferior a 10 ms. Son mínimos de regresión. Para aceptar el cambio se compara además con el aislamiento en cada nivel. Pendientes los fondos con poco contenido de alta frecuencia y la escucha perceptiva.

| voz.wav | Mejora adaptativa / aislamiento | Proyección adaptativa | p99 nativo |
| --- | ---: | ---: | ---: |
| 5 dB | +4,07 / +0,78 dB | 94,35 % | 0,563 ms |
| 15 dB | +0,40 / +0,67 dB | 99,76 % | 0,553 ms |

Supresión en la cola de ruido de 6,16 dB y retardo nativo de 30 ms. Medición directa, separada del ensayo de recuperación.

El ensayo sintético con reloj de 10 ms mueve el arranque, las tuberías, el plazo y el reinicio fuera del mezclador. Dos colas preasignadas de cuatro tramas descartan entradas en saturación y respuestas caducadas. La reserva de una respuesta permite fundir a DSP en 10 ms y volver en 40 ms. Ambas rutas llevan seis bloques de retardo total (60 ms). Se verificó la correlación frente a bloques vecinos antes y después del reinicio y la igualdad muestra a muestra del respaldo. Una respuesta omitida provocó un vencimiento a 150 ms. De 400 bloques hubo 310 en ruta adaptativa, 83 DSP y siete en transición. Se descartaron 65 solicitudes de inferencia, sin omitir salidas. El mezclador tardó 0,0354 ms p99 y 0,7354 ms máximo, sin contar el DSP. El incremento máximo atribuible al fundido fue 0,000029 a escala unitaria. En el escalón artificial de 0,5 fue 0,001042 por muestra. Estos resultados no acreditan continuidad física.

**Reproducción con voces independientes.** Se utilizaron los registros de [LibriSpeech test-clean de Panayotov y colaboradores](https://www.openslr.org/12/) ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)). No se usó la muestra no comercial 33711. En Windows con FFmpeg en PATH y la DLL mínima verificada, ejecutar desde la raíz. El script comprueba la [suma publicada](https://www.openslr.org/resources/12/md5sum.txt), concatena y remuestrea hasta 40 s de los hablantes 1089, 121 y 1221. Guarda hashes y registros por hablante en `artifacts/deepfilternet/librispeech`. Omitir `-ConRed` si ya se dispone del archivo en ese directorio.

```powershell
dotnet build AudioControl.Tests -c Release --no-restore
$sha = 'FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66'
.\scripts\validar-voces-f12.ps1 -ConRed -Sha256 $sha
```

#### Antecedentes · DLL mínima x64 · 14/12/2026

**Solo pruebas.** El DSP sigue activo. El modelo necesita en este ensayo un segundo inicial de ruido conocido. A 15 dB no supera al aislamiento (+0,54 frente a +0,55 dB). Una grabación no acredita calidad perceptiva general. La recuperación mantiene una espera de hasta dos segundos y un arranque síncrono. Faltan pruebas de arranque con habla, otros hablantes y recuperación sin bloquear la captura. Sin integración ni ZIP.

El candidato `candidate-433af066ba3a428588a8644bc141a9be` tenía ocho vulnerabilidades globales. Solo RUSTSEC-2026-0650 y 0659 alcanzaban la API C por serde_json. El proyecto independiente elimina el cargador SafeTensors de tract-nnef, el modelo embebido, las transformaciones y el registro opcional. Actualiza la cadena de flate2 y cambia anymap2 por anymap3 en liquid-core. Con la misma base RustSec del 11/12, 141 → 137 dependencias x64 (103 normales, 34 de compilación o macros), cero vulnerabilidades y cero advertencias sin exclusiones. La revisión no cubre avisos posteriores.

La adaptación inicializa los tensores, usa copia al escribir para los compartidos y limita las vistas a los búferes contiguos. Quedan conversiones nativas de pares f32 a Complex32 y la frontera C con punteros. El arnés rechaza tamaños incorrectos, alias, llamadas desde otro hilo y sesiones liberadas. No se ha demostrado ausencia de errores de memoria. Compilación Release con advertencias de Rust. SHA-256 ensayado `FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66`.

| Entrada | Mejora | Proyección | p99 de cálculo | CPU / 41 s | RAM del proceso |
| --- | ---: | ---: | ---: | ---: | ---: |
| 5 dB | +4,26 dB | 92,74 % | 0,588 ms | 1.344 ms | 201,65 MiB |
| 15 dB | +0,54 dB | 99,80 % | 0,833 ms | 1.797 ms | 220,57 MiB |

Misma voz, mezcla y proyección que en el ensayo anterior. Supresión de 5,95 dB y retardo de 30 ms en ambos casos. En el ensayo separado con fallo inducido hubo 134 respuestas y 26 bloques DSP, p99 de 0,776 ms con transporte en respuestas útiles.

En `artifacts/deepfilternet/minimal` se generan `tree.txt`, `rustsec.json`, `licenses.csv` y `notices`. Se verificaron los archivos de los paquetes y los pesos. Se conserva MIT para código y modelo, los avisos de Rust, Unicode y las modificaciones locales. nom-language usa la licencia raíz de nom 8.0.0 de la misma revisión. Se comprobó con dumpbin la dependencia de VCRUNTIME140.dll además de Windows y UCRT. Se usa el runtime instalado. No se autoriza empaquetar el runtime ni la voz.

Con el candidato indicado, la fuente original del modelo, la caché local de Cargo, Rust 1.100.1 MSVC x64 y la base local ya preparados, ejecutar desde la raíz. Sin `-Build` solo se prepara y audita. Usar el hash de la compilación revisada si difiere del ensayado.

```powershell
.\scripts\f12-minimal.ps1 -Build
dotnet build AudioControl.Tests -c Release --no-restore
$sha = 'FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66'
.\scripts\probar-deepfilter.ps1 -Minima -Sha256 $sha -Voz .\artifacts\deepfilternet\voz.wav
.\scripts\probar-deepfilter.ps1 -Minima -Sha256 $sha -Recuperacion
```

#### Antecedentes · DLL original


Se verificó el árbol limpio de `artifacts/deepfilternet/source`, origen Rikorose/DeepFilterNet, etiqueta v0.5.6, revisión `978576aa8400552a4ce9730838c635aa30db5e61`. El modelo de esa revisión coincide byte a byte por SHA-256 con el gzip del EXE anterior. Se conserva la opción MIT para el código y los pesos del repositorio con los avisos correspondientes. La voz incluida (Freesound 33711) figura como CC BY-NC 3.0 en `assets/README.md`. Queda excluida.

**Compilación local verificada.** Rust y Cargo 1.100.1 MSVC x64, `--release --locked --offline`. El script compila únicamente la biblioteca con `capi` y sin características predeterminadas. Rust rechazó la inferencia de tipos en time 0.3.28 (E0282). El script verifica el archivo original y anota el tipo de la colección en una copia aislada mediante la opción paths de Cargo. La revisión, el registro y Cargo.lock permanecen intactos. Es una compilación con modificación local, no una reproducción binaria del original. Hubo advertencias de Rust. SHA-256 de la DLL ensayada `CE227CBE1E0EC2B9C77F8215942139FF542531EE6562A97C81F624EF30FF65D6`. Cada compilación genera su propio comprobante.

**Decisión de aceptación.** Conservar el DSP. La DLL no entra en AudioControl ni en un ZIP. Hay vulnerabilidades abiertas y el ensayo de recuperación no acredita continuidad en tiempo real. Los ensayos siguientes no activan el micrófono. Los fuentes externos, binarios, avisos generados y muestras permanecen en `artifacts/deepfilternet`, fuera de Git.

#### Voz y atenuación adaptativa

Se usaron los primeros 40 s de `voz.wav` facilitado para la evaluación (mono PCM16, 48 kHz, SHA-256 `C1EDCA0940FBFC2598C5EC2230B9FEF25832BB9E17A213322453C6D35BE78016`). No hay licencia adjunta para redistribuir la grabación. Se excluye de las entregas. Es una sola muestra. La proyección de amplitud y la reducción del error cuadrático no establecen inteligibilidad perceptiva.

Se anteponen dos segundos de ruido variable, semilla 992. Se escala el ruido a la relación señal/ruido indicada durante la voz. La variante adaptativa estima el fondo durante el primer segundo, suaviza la potencia de entrada y mezcla gradualmente el resultado neuronal limitado a 6 dB con la entrada retardada 1.440 muestras. No consulta la voz limpia ni la relación señal/ruido objetivo para elegir la mezcla. El paso directo alineado mantiene la inferencia activa. El límite nativo 0 se verificó aparte con igualdad exacta, pero saltaría a retardo cero si se conmutase en vivo.

| Entrada | Motor | Mejora | Proyección | p99 de cálculo | CPU en 41 s | RAM del proceso |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 5 dB | Convencional | +0,09 dB | 99,33 % | 0,049 ms | 125 ms | 136,80 MiB |
| 5 dB | Aislamiento | +0,74 dB | 98,92 % | 0,056 ms | 156 ms | 145,21 MiB |
| 5 dB | Adaptativo | +4,26 dB | 92,74 % | 0,901 ms | 1.844 ms | 199,57 MiB |
| 15 dB | Convencional | +0,20 dB | 99,52 % | 0,032 ms | 78 ms | 171,99 MiB |
| 15 dB | Aislamiento | +0,55 dB | 99,24 % | 0,038 ms | 125 ms | 179,88 MiB |
| 15 dB | Adaptativo | +0,54 dB | 99,80 % | 0,857 ms | 1.891 ms | 218,49 MiB |

La correlación confirmó 30 ms de retardo nativo y cero en DSP. El adaptativo dejó pasar la entrada en 85 y 2.821 de los 4.000 bloques de voz, respectivamente. Sin límite, DFN3 dio +3,39 y −8,74 dB. El límite fijo de 12 dB dio +4,82 y −6,31 dB. La RAM incluye el proceso y los casos anteriores de cada serie. El p99 excluye transporte y dispositivos. Falta validar el arranque sin un segundo de ruido conocido, otros hablantes y fondos cambiantes.

**Recuperación aislada.** El auxiliar x64 de pruebas carga la DLL y los pesos verificados con estado persistente, procesa bloques mono de 480 muestras y responde por tuberías privadas. El padre mantiene el DSP convencional con tres bloques de retardo. En 160 bloques se interrumpió el hijo en el 80 y se reinició en el 100. Se observaron 134 respuestas nativas útiles y 26 bloques de respaldo, incluidos los dos arranques. p99 de transporte e inferencia de 0,887 ms en las respuestas útiles. El ensayo usa límite fijo de 6 dB. La espera al iniciar y el plazo de dos segundos para detectar un bloqueo impiden emplear este protocolo directamente en un hilo de captura. No se acredita recuperación sin cortes.

#### Seguridad y distribución

Base local RustSec `9af89d8dc6de67777f9d58b78106c8add835ea2b` del 11/12/2026, cargo-audit 0.23.0, Windows x86_64. Se verificaron los SHA-256 de los 129 archivos del grafo. El informe íntegro `capi-rustsec.json` conserva los 14 hallazgos de vulnerabilidad del espacio de trabajo y sus advertencias. El cruce por nombre y versión de `capi-findings.csv` arroja seis vulnerabilidades y siete advertencias en el grafo C, sin exclusiones de avisos.

| Componente | Dictamen para esta DLL y objetivo |
| --- | --- |
| bytes 1.4.0, RUSTSEC-2026-0007 | No se encontró uso directo de BytesMut::reserve en los lectores inspeccionados. Fijar 1.11.1. |
| tar 0.4.40, RUSTSEC-2026-0067 y 0068 | El modelo fijado por hash se lee en memoria sin extracción a disco. El lector sí interpreta cabeceras PAX. Fijar 0.4.45. |
| time 0.3.28, RUSTSEC-2026-0009 | Solo compilación vía liquid. La anotación local no corrige el análisis RFC 2822. Fijar 0.3.47. |
| tract-nnef 0.19.16, RUSTSEC-2026-0217 | La API carga ONNX, no ofrece modelos NNEF arbitrarios. La rama 0.21 corregida restringe time a versiones anteriores a 0.3.42. Evaluar tract 0.22.2 y su ndarray compatible. |
| transpose 0.2.2, RUSTSEC-2023-0080 | Dependencia de rustfft. Las dimensiones son fijas en el ensayo. Corregir el desbordamiento en 0.2.3. |
| Advertencias | Revisar anyhow 1.0.103, memmap2 desde 0.9.11 y rand 0.8.6 por avisos de seguridad. El grafo actual no activa log de rand. ahash 0.7.6 retirado, candidato 0.7.8. adler, anymap2 y paste sin mantenimiento. No se sustituyen automáticamente. |

**Candidato separado.** Cargo resolvió en una copia los cambios precisos de bytes, transpose, anyhow, rand y ahash. El bloqueo parcial baja de 14 a 12 vulnerabilidades globales, pero aún no se han obtenido todos los archivos. No es una DLL corregida. La actualización restante se detuvo por falta de anymap3 y denegación del socket a crates.io. No se modificó el checkout original. La rama nueva puede requerir adaptar la API de tract. Revisar todo cambio transitivo y los avisos antes de compilar. El script externo no ejecuta la biblioteca ni reemplaza binarios.

**Avisos.** `notices/THIRD-PARTY.txt` reúne DeepFilterNet, los pesos, la modificación local y los 129 componentes, incluidas las 50 dependencias exclusivas de compilación o macros. Se incorporaron los avisos de [RealFFT](https://github.com/HEnquist/realfft/blob/master/LICENSE) y [crunchy](https://github.com/eira-fransham/crunchy/blob/master/LICENSE) publicados por sus autores, y la opción Apache-2.0 para half. Se adjuntan los avisos y licencias de la biblioteca estándar Rust. Hay que regenerarlos para cada grafo nuevo. El uso local de VCRUNTIME140.dll no concede [derechos de redistribución](https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files?view=msvc-170). No se incluye dicho runtime.

#### Reproducción histórica de la DLL original

Con el SDK, Rust MSVC x64, cargo-audit, la caché y la base indicados, ejecutar en un equipo con acceso a crates.io y GitHub el siguiente comando. Crea una copia nueva bajo `artifacts/deepfilternet/candidate-*`. Si falla, conservar la salida. Revisar `lock.diff`, `capi-dependencies.txt` y `rustsec.json` cuando finalice la resolución. La auditoría devuelve error mientras haya vulnerabilidades, incluidas las del espacio de trabajo completo.

```powershell
powershell -NoProfile -File .\scripts\preparar-seguridad-f12.ps1 -ConRed
```

Para reproducir el ensayo de la DLL original, compilar primero los tests si su binario no está actualizado. El auxiliar se compila desde una copia aislada para evitar que el SDK sustituya el bloqueo de los tests. La auditoría final es local y debe señalar el bloqueo actual.

```powershell
dotnet build AudioControl.Tests -c Release --no-restore
powershell -NoProfile -File .\scripts\probar-deepfilter.ps1 -Voz .\artifacts\deepfilternet\voz.wav
powershell -NoProfile -File .\scripts\probar-deepfilter.ps1 -Recuperacion
powershell -NoProfile -File .\scripts\auditar-deepfilter.ps1
```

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
