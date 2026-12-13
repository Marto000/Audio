# Captura experimental de micrófono · 4A

Implementación experimental y verificación simulada completadas. Por decisión del propietario, la validación física de 4A–4D queda aplazada hasta la campaña final del desarrollo. Las comprobaciones G, J, M y N del bloque 3 conservan su propio estado. [Registro del bloque 3](BLOCK_3_VALIDATION.md#requisitos-pendientes-de-aceptación-definitiva)

## Uso

En desarrollo, **Profesional** y **Desarrollador** muestran el inventario de entradas. En **Básico** la sección está disponible durante la validación. Seleccionar una entrada actualiza su disponibilidad. Para habilitar la orden manual de captura, arranca con:

```powershell
dotnet run --project AudioControl.App/AudioControl.App.csproj -c Release --no-build --no-restore -- --validate-microphone
```

Selecciona el micrófono y pulsa **Iniciar captura**. **Detener captura** también cancela la preparación. El estado se muestra en la sección y en la barra lateral mientras se prepara, captura o libera el flujo. En **Desarrollador** los detalles incluyen contadores y código técnico. `--validate-duplication` y `--validate-microphone` son independientes y pueden combinarse. `--disable-routing` conserva su alcance sobre enrutamiento. Ningún argumento inicia audio por sí solo ni se guarda una orden de inicio.

## Arquitectura

- **Core.** `IMicrophoneCapture`, estados, errores, formato y métricas agregadas. Carece de contratos de UI y de referencias a WASAPI.
- **Audio.** `MicrophoneEngine` arbitra inicio, parada, suspensión y cierre. `IMicrophoneBackend` y `IMicrophoneStream` permiten pruebas sin hardware. `WindowsMicrophoneBackend` usa MMDevice y las declaraciones WASAPI del SDK que ya usa el repositorio. Usa un único trabajador por sesión para abrir, usar, detener y liberar COM y para mantener el mutex de micrófono durante todo ese intervalo. `MicrophoneSignal` normaliza cada muestra para medirla sin reescribir PCM.
- **App.** MVVM reutiliza las instantáneas de inventario y muestra micrófonos según el ID estable de Windows. La selección queda en memoria y se preserva al actualizar el inventario cuando el mismo ID sigue presente. El motor comprueba nuevamente disponibilidad, dirección e identidad y no sustituye el dispositivo. La interfaz recibe solo los resultados agregados. La barra lateral mantiene visible el estado al navegar.
- **Procesamiento futuro.** El punto de extensión está en Audio, entre decodificación validada y medición. Conviene introducir bloques float normalizados, conservando mapa y número de canales y frecuencia del origen hasta el filtro que exija otros. Una futura cadena de etapas compiladas puede declarar tasas, disposición de canales, tamaño de bloque y retardo. Aplicar cambios de parámetros mediante una instantánea inmutable al límite de bloque y reinicializar las etapas con estado tras cambios de formato o discontinuidades según su contrato. El orden debe respetar dependencias del algoritmo y su referencia. En 4A se analiza cada paquete en la sesión que lo posee, sin cargar módulos dinámicos.

## Formato y límites

WASAPI compartido, por eventos, con formato de mezcla, sin reproducción y con `NoPersist`. Se aceptan PCM16, PCM24 empaquetado, PCM32 e IEEE Float32. `WAVEFORMATEXTENSIBLE` admite subtipos PCM y Float, metadatos de bits válidos y máscara de canales coherentes (o máscara cero). En PCM se admiten de 2 bits válidos al ancho del contenedor, alineados a la izquierda según el formato extensible, incluido PCM24 en contenedor de 32 bits. Float exige 32 bits válidos. Se comprueba coherencia de alineación y tasa de bytes, mono o estéreo y 8–192 kHz. El rango permite perfiles HFP y 44,1/48 kHz sin remuestreo. Matrices con más de dos canales quedan pendientes de validar su tratamiento. Los canales se analizan todos y el RMS agrega energía por muestra, sin mezclar canales para producir audio.

Un buffer administrado de un paquete, sin colas, con máximo de **32.768 tramas × 8 bytes = 256 KiB** para PCM. Windows asigna su búfer de captura y el motor valida su capacidad antes de iniciar. El límite de 256 KiB se refiere al almacenamiento administrado de PCM, sin incluir búfer de Windows, pila, objetos ni memoria de terceros. Se cuenta y omite un paquete inválido o que exceda la capacidad. Los paquetes silenciosos cuentan como ceros y los valores no finitos se tratan como cero para el análisis. El búfer se limpia tras consumir los bytes y de nuevo al terminar. El indicador de saturación es detección digital a escala completa, no diagnóstico sobre un previo analógico.

### Cambios de captura en 9D

El trabajador contrasta las posiciones de trama de paquetes consecutivos del mismo flujo. Un salto o la marca de discontinuidad de WASAPI reinician la cadena una sola vez por paquete. Si la marca temporal es inválida, se cuenta el error y se descarta la referencia de posición hasta la siguiente válida. Estas observaciones no estiman automáticamente las tramas perdidas.

Se comprueban estado y formato también al drenar paquetes continuos. Los paquetes malformados no renuevan el plazo del supervisor y se borra el búfer completo. Ante baja confirmada o identidad duplicada de la entrada seleccionada, la vista solicita parada. Una ausencia en un inventario parcial no se interpreta por sí sola como desconexión. El trabajador sigue comprobando directamente el dispositivo. Una reconexión requiere otra orden manual. Al cerrar se espera la liberación del flujo, el mutex y el trabajador y se detiene el temporizador de la vista.

## Estados, recuperación y privacidad

**Inactivo → Preparando → Capturando → Deteniendo → Inactivo.** Errores pasan a **Error** después de intentar liberar los recursos. Se informa acceso denegado, dispositivo deshabilitado, pérdida del endpoint, formato no admitido o cambiado y otros errores de audio. Un error de privacidad puede manifestarse con acceso denegado, con silencio o con un error dependiente de la configuración de Windows y el controlador. 4A informa el resultado disponible y carece de mecanismos para cambiar permisos.

El trabajador espera eventos o cancelación con un máximo de 250 ms por espera. Comprueba periódicamente estado y formato (una vez por segundo mientras recibe control de Windows). El supervisor comprueba cada 50 ms y solicita cancelación tras 3 s sin progreso en preparación o captura. Si transcurren 3 s desde la orden de parada o el comienzo de la limpieza, muestra **Pendiente de liberación**. Una llamada nativa bloqueada puede superar ese plazo. La propiedad y la exclusión se conservan hasta que el trabajador realmente termina de liberar. El cierre de ventana espera de forma asíncrona, de modo que el estado sigue visible. Se solicita parada ante suspensión o cierre de sesión. Reanudación y reconexión nunca solicitan un inicio. Si no pueden registrarse las notificaciones de energía, el modo de captura queda deshabilitado.

La exclusión `Local\AudioControl.Microphone.4A` coordina instancias en la misma sesión de Windows. WASAPI compartido permite otros clientes de audio y el mutex de duplicación es independiente. En auriculares Bluetooth Classic, el sistema puede cambiar el perfil de reproducción al abrir la entrada HFP. Este efecto del endpoint se debe comprobar en hardware. La sección de micrófono carece de setters de Windows, grabación, reproducción, red, telemetría y persistencia de identificadores, audio o medidas. Los errores de captura muestran categoría y HRESULT en memoria. [Investigación de Bluetooth y WASAPI](MICROPHONE_RESEARCH.md#captura-y-formatos)

## Métricas

Se publica un agregado aproximadamente cada 100 ms y la vista lo muestrea con un temporizador de 100 ms durante la operación. Las ventanas dependen del progreso real del trabajador. Al terminar se conservan contadores de diagnóstico de la última sesión solo en memoria; pico, RMS y ocupación visibles vuelven a cero.

| Métrica | Unidad y significado |
| --- | --- |
| Estado y formato | Estado, Hz, canales, ancho y bits válidos del flujo. El formato mostrado puede corresponder a la última sesión hasta el siguiente inicio. |
| RMS y pico | Valor lineal normalizado en la instantánea, mostrado en dBFS con 20·log10. Cero equivale a −∞ dBFS. RMS agrupa muestras de todos los canales, pico usa el máximo absoluto. El medidor gráfico se limita a escala completa. dBFS mide nivel digital y no presión sonora. |
| Saturación | Alguna muestra finita alcanza el mínimo o máximo representable entero, o magnitud ≥ 1 en float. Es un indicador de nivel de la ventana, sin detección de voz. |
| Duración | Segundos de reloj monotónico desde que empezó el flujo. |
| Recibidas y descartadas | Tramas acumuladas por sesión. Recibidas incluye silencios y descartes detectados en el motor. Los paquetes inválidos o grandes cuentan como descartes. WASAPI puede señalar una pérdida sin cuantificarla. |
| Discontinuidades | Paquetes con el flag de discontinuidad de WASAPI. |
| Ocupación y capacidad | Máximo de tramas del paquete observado por ventana, acotado a la capacidad en tramas de ese flujo. El motor no mantiene una cola entre paquetes; esta medida no estima el total pendiente en el controlador. |
| Procesamiento interno | Milisegundos acumulados de medición de paquetes aceptados en la ventana. Excluye la espera del dispositivo, marshaling, búfer del SO y presentación. No mide la latencia acústica. |
| Errores | Categoría técnica y código si está disponible, sin mensaje nativo, ruta ni ID de endpoint. |

## Verificación automatizada y muestra sintética

Restauración bloqueada correcta y Release con 0 errores. Las 5 advertencias de compilación fueron `NU1900`, incluida la del proyecto temporal de WPF. **365 pruebas superadas** (326 existentes y 39 nuevas), sin fallos ni omisiones. La auditoría directa y transitiva terminó con código 0 y el CLI imprimió que no había paquetes vulnerables en los orígenes actuales, pero también emitió `NU1900` por la denegación del socket del origen NuGet. La auditoría externa permanece **no concluyente**. [Dependencias](DEPENDENCIES.md)

Se midieron 2.400.000 tramas sintéticas en paquetes de 480 muestras, con silencio, seno, impulso, saturación y ruido generado. Se verificaron RMS, saturación y ocupación máxima de 480/480 tramas con cero descartes en esa carga. El mayor tiempo acumulado de análisis de un lote de 1.000 paquetes fue 18,050 ms. Los 100 ciclos simulados liberaron 100 flujos y 100 reservas, con un fallo inducido cada diez ciclos y recuperación mediante orden manual.

| Muestra del proceso de pruebas, ejecución aislada | CPU acumulada (ms) | RAM residente (MiB) | Memoria privada (MiB) | Hilos | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Inicio | 453,12 | 92,98 | 51,37 | 20 | 375 |
| Final | 859,38 | 99,15 | 54,25 | 22 | 692 |
| Después de GC explícita | 859,38 | 103,61 | 59,41 | 22 | 380 |

CPU incremental observada de aproximadamente 406,26 ms, incluido el proceso de pruebas, el análisis y los ciclos. La mayor parte del aumento de handles desapareció tras la GC en esa ejecución. Estas muestras describen el proceso de pruebas, no AudioControl con dispositivos ni el ciclo de vida de recursos COM nativos. No demuestran ausencia de fugas y no se extrapolan a otros equipos. La GC explícita es parte de la prueba de diagnóstico, no del motor ni de su despliegue.

## Validación física conjunta 4A–4D

Protocolo conservado para la campaña final. Las comprobaciones físicas de esta sección siguen pendientes.

1. Abrir en modo normal. Revisar inventario, teclado, foco visible, Narrador, español e inglés, y temas claro y oscuro. Verificar que la captura y los efectos experimentales permanecen deshabilitados y que Inicio, Mezclador y enrutamiento siguen disponibles.
2. Abrir con `--validate-microphone` y comprobar que el selector no inicia audio. Iniciar manualmente en una entrada USB o analógica, y repetir con inalámbrica o Bluetooth si están disponibles. Anotar tipo, formato, tiempos de inicio y parada, nivel, silencios, indicador activo y cambio HFP si procede. Con todos los efectos desactivados, comparar entrada y salida.
3. Con una señal local controlada, activar cada efecto, mover los ajustes, combinar etapas y restablecer. Comparar solo medidores y estados, incluidos atenuación de un ruido estable, respuesta a ráfagas, techo digital y ausencia de amplificación de silencio. Reservar la escucha comparativa para un mecanismo autorizado posteriormente.
4. Durante la sesión, comprobar parada, desconexión y reconexión, suspensión y reanudación, cierre durante preparación o captura y exclusión entre dos instancias. Verificar que reanudar, reconectar o seleccionar no reinicia. Si ya hay una restricción de privacidad o dispositivo deshabilitado, registrar la respuesta sin alterar Windows.
5. Con una aplicación que ya use el micrófono, comprobar coexistencia. En un ensayo de duplicación autorizado, verificar parada independiente con los dos parámetros de validación. Comprobar liberación, ausencia de reproducción, grabaciones o medidas persistidas, y observar recursos y discontinuidades durante captura repetida. Registrar solo agregados.
6. **Regresión 9D.** En Básico comprobar la parada en Ultracompacto y el restablecimiento. En Profesional comparar paso directo y filtro paso alto, variar mantenimiento y profundidad de puerta, observar la ganancia automática en pausas y probar los techos base y ajustable. En Desarrollador registrar ventanas de cálculo, capacidad, descartes, discontinuidades y marcas inválidas. Usar ambos idiomas. Un cambio de formato autorizado debe terminar la captura y permitir un nuevo inicio manual.
7. Guardar y cargar solo efectos en un perfil de prueba. Verificar que esas operaciones no actúan sobre niveles, silencios o roles de Windows. Comprobar que actualizar el perfil conserva sus efectos, que el atajo de dispositivos no los carga y que al reabrir la aplicación no se aplican. Quitar el ajuste de prueba. Confirmar que la edición pública oculta la captura y los controles experimentales de perfiles aun con los argumentos de validación.
8. **Aislamiento 9F.** En desarrollo, probar el conmutador con teclado y Narrador en los tres formatos, ambos temas e idiomas. Iniciar solo a mano. Con material local autorizado y niveles repetibles, alternar paso directo, reducción estacionaria y aislamiento al 10, 80 y 100 %. Incluir pausas, ventilador, teclado, golpes, ambiente cambiante y habla suave con consonantes, inicios y finales. Comprobar exclusión entre modos y ausencia de recortes digitales al cambiar intensidad, combinar paso alto, puerta, AGC, compresor y limitador o restablecer. Repetir guardado y carga sin iniciar la captura.
9. Registrar en D6 formato, efectos previos de Windows, niveles, periodicidad, atenuación, descartes, cálculo máximo por paquete, CPU y memoria durante una sesión prolongada y tras suspensión o retirada de la entrada. Detener ante errores o crecimiento sostenido. Verificar silencio, liberación y recuperación solo manual. Sin cambiar efectos del sistema, grabar ni usar 9E. La escucha A/B, la inteligibilidad y la latencia acústica quedan pendientes de un medio de comparación autorizado. Los medidores no permiten aprobarlas. [Ensayos sintéticos y límites](VOICE_ISOLATION_RESEARCH.md)

Los pendientes G, J, M y N del bloque 3 permanecen abiertos. [Procesamiento y límites de 4B–4D](MICROPHONE_PROCESSING.md)
