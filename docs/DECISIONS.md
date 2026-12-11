# Decisiones

- Se usa SLNX y se compila la aplicación para x64. Core no depende de WPF, Windows ni NAudio.
- App compone el arranque explícitamente. Las preferencias por usuario se guardan en LocalAppData y se aplican tras guardarlas.
- La fase 1A observa endpoints con APIs documentadas de Core Audio. Usa un trabajador MTA, notificaciones y una consulta periódica de respaldo si alguna lectura o suscripción falla.
- Los roles Console, Multimedia y Communications se consultan individualmente por sentido y pueden coincidir en el mismo endpoint. El ID de endpoint se trata como opaco. Es persistente entre reinicios ordinarios, pero puede cambiar si se reinstala el controlador o el dispositivo reaparece como otra instancia. [Roles de dispositivo](https://learn.microsoft.com/windows/win32/coreaudio/device-roles) · [Identificadores de endpoint](https://learn.microsoft.com/windows/win32/coreaudio/endpoint-id-strings)

## Volumen y silencio en 1B

El volumen usa el escalar documentado de `IAudioEndpointVolume` de 0 a 1 y se presenta como un porcentaje entero entre 0 y 100. El controlador puede cuantizar el nivel al paso más cercano. La reactivación usa `SetMute(false)`, preservando el nivel actual. El porcentaje de endpoint y el de cada sesión del mezclador son ajustes distintos. En modo exclusivo, el efecto depende de que el dispositivo disponga de control físico o dependa de la ruta de volumen de software. [SetMasterVolumeLevelScalar](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nf-endpointvolume-iaudioendpointvolume-setmastervolumelevelscalar) · [Controles de volumen del endpoint](https://learn.microsoft.com/windows/win32/coreaudio/endpoint-volume-controls)

El escritor recibe el ID al que el usuario dirigió la edición, incluso si cambia el predeterminado durante el gesto. Se comprueba de nuevo que ese ID siga activo antes de la escritura. Una desconexión entre la última comprobación y la llamada puede invalidar el endpoint. En ese caso se muestra el error y se consulta el inventario, sin reenviar la escritura a otro endpoint. La interfaz deshabilita cada operación si falta su lectura o si el controlador rechaza esa operación por incompatibilidad.

## Dispositivo predeterminado

`IMMDeviceEnumerator` permite enumerar, recuperar el predeterminado y suscribirse a cambios. Su contrato público no ofrece un método para establecer el predeterminado global. La alternativa con soporte es que el usuario seleccione la entrada o salida desde Configuración de sonido, o los roles disponibles desde el panel de sonido clásico. AudioControl abre la página oficial con el URI documentado `ms-settings:sound`. Para reproducir o grabar audio propio, un cliente WASAPI puede abrir explícitamente un endpoint mediante su ID sin afectar al predeterminado del sistema. [IMMDeviceEnumerator](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-immdeviceenumerator) · [Selección predeterminada de Windows](https://learn.microsoft.com/windows-hardware/drivers/audio/default-audio-endpoint-selection) · [URI de Configuración](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings-app)

1C usa `IPolicyConfig.SetDefaultEndpoint` como excepción explícita para Windows 11 x64. El adaptador enlaza CLSID `870AF99C-171D-4F9E-AF0D-E63DF40C2BC9` con IID `F8679F50-850A-41CF-9C72-430F290290C8`. Invoca exclusivamente el slot 13 de la vtable, contando los tres métodos de IUnknown. La firma usa HRESULT, un identificador de endpoint UTF-16 y un ERole de 32 bits. Se contrastó la posición y firma con fuentes independientes de interoperabilidad y se verificó la activación y QueryInterface en Windows x64, compilación 26300. La comprobación de compatibilidad fue de solo lectura y no ejercitó el método de escritura en hardware. [Referencia de ABI en EarTrumpet](https://github.com/File-New-Project/EarTrumpet/blob/master/EarTrumpet/Interop/MMDeviceAPI/IPolicyConfig.cs) · [Referencia de firma en SoundSwitch](https://github.com/Belphemur/SoundSwitch/blob/dev/SoundSwitch.Audio.Manager/Interop/Interface/Policy/IPolicyConfig.cs)

La interfaz carece de contrato público y Microsoft puede retirar o alterar su disponibilidad, ABI y comportamiento por rol. Una firma o un slot incorrectos pueden terminar el proceso. Se enlaza sólo la variante contrastada. El resultado de cada rol se consulta con la API pública al final del grupo. Consola y Multimedia son dos peticiones separadas y Windows puede asociar sus resultados. AudioControl informa cambios parciales y conserva lo que Windows haya aplicado. Algunas aplicaciones mantienen el endpoint anterior hasta que reinician su flujo, según sus propias políticas de enrutamiento. [Roles de dispositivo](https://learn.microsoft.com/windows/win32/coreaudio/device-roles) · [Enrutamiento de flujos](https://learn.microsoft.com/windows/win32/coreaudio/getting-the-default-device-endpoint-for-stream-routing)

## Salida por aplicación

Windows permite que el usuario elija la salida de una aplicación desde el mezclador de volumen (`ms-settings:apps-volume`). El contrato público de MMDevice y WASAPI permite abrir un endpoint para flujos propios, y los controles documentados de sesión manejan volumen y silencio. No se encontró una API pública equivalente para imponer de forma persistente el endpoint de un proceso ajeno. Las opciones soportadas que quedan por evaluar son abrir el mezclador de Windows o que la aplicación de origen seleccione su propio dispositivo. Enrutar copias por captura loopback sería procesamiento adicional y mantendría la reproducción original. [Mezclador de Windows](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings-app) · [Selección de endpoint para un flujo](https://learn.microsoft.com/windows/win32/coreaudio/getting-the-default-device-endpoint-for-stream-routing) · [Sesiones de audio](https://learn.microsoft.com/windows/win32/coreaudio/audio-sessions)

## Identidad de sesiones en 2A

La identidad operativa de una sesión combina endpoint e identificador de instancia. Si Windows omite el identificador de instancia, se usa una clave transitoria mientras se conserva su referencia COM. El PID pertenece a la observación actual. Windows puede reutilizarlo. Si el proceso es accesible, se considera su hora de creación y se usa AUMID o la ruta del ejecutable como clave de agrupación. Los hosts compartidos conocidos, las sesiones multiproceso sin atribución fiable y los procesos inaccesibles se muestran por separado. Windows puede devolver el PID inicial de una sesión multiproceso. Los sonidos del sistema se identifican con `IsSystemSoundsSession` y se agrupan entre salidas. [GetProcessId](https://learn.microsoft.com/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessioncontrol2-getprocessid) · [GetSessionInstanceIdentifier](https://learn.microsoft.com/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessioncontrol2-getsessioninstanceidentifier)

La identificación depende de los datos que devuelvan Windows y el proceso. Dos instancias del mismo ejecutable local se consideran la misma aplicación. Un host no reconocido puede representar varios productos. Procesos protegidos, terminados o inaccesibles pueden mostrar un nombre alternativo, un icono genérico y una sesión aislada. El icono de un ejecutable empaquetado puede ser el del binario y diferir del mosaico del paquete. Si un PID ya se reutilizó antes de que se observe por primera vez una sesión antigua, Core Audio no entrega una marca temporal para resolver esa ambigüedad. Al observar un cierre o expiración se libera la referencia y el estado final permanece visible hasta la siguiente instantánea estructural.

El estado activo de Core Audio indica que hay un flujo de la sesión en ejecución. La actividad visual usa el pico normalizado que entregue `IAudioMeterInformation`. Un pico cero indica que en la muestra no se detectó una señal a la resolución mostrada. La disponibilidad del medidor depende de la sesión. [Estados de sesión](https://learn.microsoft.com/windows/win32/api/audiopolicy/ne-audiopolicy-audiosessionstate) · [IAudioMeterInformation](https://learn.microsoft.com/windows/win32/api/endpointvolume/nn-endpointvolume-iaudiometerinformation)

## Volumen y silencio de sesiones en 2B

Mezclador usa el escalar y el silencio independientes de `ISimpleAudioVolume` para sesiones de reproducción en modo compartido. El volumen general de salida se gestiona desde Inicio. Cada acción usa los destinos visibles y compatibles del grupo en el momento de solicitarla, incluso si pertenecen a distintas salidas. Se omiten escrituras redundantes y se verifica cada destino al final del grupo. Si una sesión expira, cambia de observación o falla, se conserva lo que Windows haya aplicado al resto. Windows puede invalidar una sesión entre la última comprobación y el setter. Se verifica el resultado disponible y los cambios simultáneos de otras aplicaciones pueden producir un estado sin confirmar. [ISimpleAudioVolume](https://learn.microsoft.com/windows/win32/api/audioclient/nn-audioclient-isimpleaudiovolume) · [Controles de volumen de Core Audio](https://learn.microsoft.com/windows/win32/coreaudio/endpoint-volume-controls)

Con filtros de salida o estado, el alcance se limita a las sesiones visibles y se indica en la tarjeta. Buscar por PID o nombre selecciona los grupos que coinciden y deja visibles las sesiones de esos grupos que cumplen los filtros. Los estados mixtos representan valores distintos a la precisión mostrada. La acción de grupo silencia cuando alguna sesión legible está reactivada y reactiva cuando todas las legibles están silenciadas. Un error de lectura se informa para ese destino. AudioControl sólo escribe sobre las instancias solicitadas. Windows puede conservar el volumen y silencio de una sesión de reproducción y heredarlos al abrir otra con la misma identidad de sesión. [Persistencia de sesiones de audio](https://learn.microsoft.com/windows/win32/coreaudio/audio-sessions)

La corrección de 1B.1 inspira dos garantías. La decisión de alternar se calcula en el trabajador a partir de lecturas efectivas y puede ejecutar `SetMute(false)` aunque el botón aún muestre un estado anterior. Una lectura confirmada lleva la revisión del trabajador y una instantánea anterior carece de prioridad sobre ella. El GUID identifica las notificaciones propias de volumen y silencio. Se relee después del intento y los eventos externos fuerzan su propia reconciliación. [OnSimpleVolumeChanged](https://learn.microsoft.com/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessionevents-onsimplevolumechanged)

## Investigación de salida por aplicación en 2C.1

Se conserva el mezclador oficial de Windows como alternativa mediante `ms-settings:apps-volume`. Se verificó el getter privado de la factoría moderna en 26300.10248 x64 para preferencias vacías. La variante anterior devolvió `E_NOINTERFACE`. La prueba está aislada de App y el getter se limita a la revisión verificada. La configuración de destino y las sesiones efectivas se presentan por separado.

Clasificación **B, parcialmente viable**. Chrome confirmó persistencia de una asignación explícita tras una reapertura completa, con coincidencia en Consola y Multimedia y Comunicaciones en Predeterminado. El reproductor multimedia se detecta como sesión multiproceso. Su paquete y AUMID describen al PID reportado y el diagnóstico lo mantiene como ambiguo, sin consultar su política. El propietario confirmó la persistencia tras reiniciar y la restauración individual desde Configuración. Wallpaper Engine mantuvo su salida. Siguen por verificar la clave persistente exacta, las aplicaciones empaquetadas y la escritura privada. La [investigación de enrutamiento](AUDIO_ROUTING_RESEARCH.md) recoge ABI, fuentes, licencias, resultados y plan físico futuro.

## Ensayo aislado del setter en 2C.2

Se contrastó el slot 25, la firma x64 y el empaquetado del HSTRING con referencias independientes. La prueba se limita a Chrome Win32, sin paquete ni AUMID, con una sola identidad de proceso verificable y Windows 11 x64 26300.10248. El retorno a Predeterminado pasa HSTRING nulo por rol. El propietario confirmó la escritura privada y la restauración por rol en Chrome en 26300.10248 x64, junto con las 15 comprobaciones físicas de 2C.2. El cliente no ejecuta al arrancar ninguna operación privada. La escritura exige el modo de validación de esa ejecución y la acción **Aplicar prueba**.

Se compara la política que vio el usuario con la lectura fresca. Una mutación entre Console y Multimedia puede dar confirmación parcial. La información del flujo después del intento permanece separada de la preferencia. El resultado nunca provoca reapertura ni restauración automática. [Investigación y fuentes de ABI](AUDIO_ROUTING_RESEARCH.md#contrato-de-escritura-contrastado-para-2c2)

## Consolidación de 2C.3

El propietario confirmó las 20 pruebas físicas de 2C.3. El lanzamiento ordinario admite escritura experimental explícita para Chrome Win32 validado en 26300.10248 x64. La desactivación local tiene prioridad. Las lecturas de Win32 adicionales requieren prueba de identidad. La escritura de otro producto necesita evidencia física independiente. La política persistente procede siempre de Windows, la preferencia se compara de nuevo antes de aplicar y el inventario de salida se usa para mostrar disponibilidad sin modificar una asignación ausente.

## Motor de duplicación en 3A

Se usa loopback de endpoint y un render compartido. Cada flujo conserva su formato nativo verificado y el motor adapta PCM a las frecuencias y canales admitidos. Se limita la cola a 200 ms, se aplica una ganancia interna fija de 0,10 y se genera silencio ante falta de muestras. Ante desbordamiento se descartan los cuadros más antiguos. La compensación adaptativa de deriva queda para 3D.

Se exige `--validate-duplication` y una acción explícita. Las pruebas usan el mismo motor sobre una fuente y un destino simulados. Al cerrar o perder un endpoint, se detiene el trabajador y se liberan los flujos. [Diseño de 3A y validación física](AUDIO_DUPLICATION_ENGINE.md)

## Aislamiento de destinos en 3B

Se conserva una sola captura y una única operación por sesión de Windows. Cada destino tiene cola, conversión y trabajador COM independientes. Los bloqueos de cola quedan dentro del procesamiento PCM. Así, la espera en el controlador de una salida queda aislada de la captura y de los renders restantes. Se limita la selección a cuatro destinos para acotar trabajo, memoria y número de flujos. Cualquier ampliación requiere repetir las mediciones del nuevo límite.

El conjunto se fija al empezar. Se permite parar una copia sin alterar las demás y se detiene la captura cuando no queda ninguna. La incorporación de destinos y la recuperación se realizan mediante un nuevo inicio manual. Las pruebas físicas exhaustivas se concentran en 3G. [Registro del bloque 3](BLOCK_3_VALIDATION.md)

## Volumen de las copias en 3C

El nivel digital se aplica al renderizar los cuadros. Esto permite ajustar también las muestras que ya están en el búfer. La ganancia objetivo es el producto de los porcentajes normalizados, con valor cero al activar cualquier silencio. Cada nivel retiene su porcentaje al silenciar y cada trabajador aplica una rampa lineal de 10 ms en cuadros de salida. La duración limita el salto entre muestras en cambios bruscos y mantiene breve la transición. Un nuevo objetivo parte del último valor aplicado y conserva el flujo abierto.

El porcentaje y el silencio se publican juntos en una sola palabra atómica. Se consume el estado más reciente por bloque y la carga no depende del número de ajustes anteriores. La restauración aplica primero el 10 % a los destinos y luego el 100 % general, conservando el silencio de cada control. [Ganancia digital](AUDIO_DUPLICATION_ENGINE.md#ganancia-digital-en-3c)

## Compensación temporal en 3D

Se eligió PI por destino con aporte de deriva por QPC cuando ambas referencias son fiables. La ocupación permanece disponible como señal de realimentación. El rango de arranque de ±1.000 ppm se amplió hasta ±1.250 ppm para recuperar margen de cola en los extremos simulados. El paso de interpolación cambia con fase continua. El retardo manual se fija al arrancar y se suma al objetivo del perfil con un presupuesto PCM acotado. [Algoritmo y límites](AUDIO_SYNCHRONIZATION.md)

## Captura de árboles de procesos en 3E

Se usa el modo de inclusión de Process Loopback sobre un PID validado, con formato PCM explícito y un plazo de espera de activación. Las sesiones empaquetadas, compartidas o ambiguas quedan fuera del alcance inicial. El proceso de captura conserva su identidad al iniciar y el fallo finaliza la copia. Las salidas conocidas del original se comprueban antes y durante el ensayo. [Identificación y activación](APPLICATION_AUDIO_DUPLICATION.md)

## Compatibilidad de hardware

| Tipo | Aspectos por validar |
| --- | --- |
| USB | Windows puede exponer entradas y salidas separadas. Probar desconexión, diferentes puertos, controladores del fabricante y reaparición de IDs. [Controlador USB Audio 2.0](https://learn.microsoft.com/windows-hardware/drivers/audio/usb-2-0-audio-drivers) |
| Bluetooth | Los auriculares pueden tener sólo salida A2DP o también entrada HFP. Windows 11 puede unificar perfiles y cambiar formato al usar el micrófono. Verificar reconexión y latencia. [Bluetooth Classic Audio](https://learn.microsoft.com/windows-hardware/drivers/bluetooth/bluetooth-classic-audio) |
| HDMI y DisplayPort | La presencia, los formatos y el volumen dependen del controlador de gráficos y del monitor o receptor. Probar suspensión, cambio de pantalla y conexión. [Selección y factores de forma](https://learn.microsoft.com/windows-hardware/drivers/audio/default-audio-endpoint-selection) |
| Integrado | Los jacks pueden admitir detección física, según el controlador. Probar entrada, salida, jack y dispositivos deshabilitados. [Estados de endpoint](https://learn.microsoft.com/windows/win32/coreaudio/device-state-xxx-constants) |

## Duplicación y sincronización

- Para duplicar una mezcla, evaluar WASAPI loopback en el endpoint de origen en modo compartido y un flujo de renderizado por cada salida secundaria. El loopback de endpoint tiene restricciones de modo exclusivo y contenido protegido. La captura por proceso de Windows es otra opción si se necesita incluir o excluir el árbol de un proceso. [Loopback de endpoint](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) · [Ejemplo oficial de loopback por aplicación](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)
- Evitar que una salida de la aplicación vuelva a entrar en la captura. Excluir el propio proceso cuando el enfoque lo permita o impedir que el endpoint de origen se configure como destino. La monitorización de entradas podría añadir realimentación acústica.
- Medir latencia por ruta, compensar las diferencias iniciales con búferes y estimar deriva a partir de posiciones de reloj y marcas QPC. Evaluar remuestreo adaptativo para mantener los búferes estables entre endpoints con relojes independientes. Bluetooth, el DSP de los dispositivos y la suspensión pueden variar el retardo. Las métricas del flujo no sustituyen una medición acústica. [IAudioClock::GetPosition](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudioclock-getposition) · [Audio de baja latencia](https://learn.microsoft.com/windows-hardware/drivers/audio/low-latency-audio)

El usuario confirmó la validación física de escritura de 1C. El usuario confirmó las 19 pruebas físicas de 2B. Queda por validar la compatibilidad en otras compilaciones de Windows 11 x64. También queda por decidir el formato de distribución.

## Recuperación manual y retención de recursos en 3F

Los plazos señalan un bloqueo y cancelan el flujo afectado. La exclusión dura hasta el retorno de los trabajadores y la limpieza del callback de proceso. Los destinos sanos conservan su propio flujo y una sesión parcial se recupera mediante un nuevo inicio explícito. Se eligió mostrar la espera y conservar el seguimiento hasta la liberación, incluso al cerrar la ventana. [Plazos y estados](AUDIO_RESILIENCE.md#estados-y-recuperación)

## Captura y medición de micrófono en 4A

Se usa WASAPI compartido por eventos sobre el endpoint explícito. Se eligieron las interfaces públicas nativas para conservar formato extensible, flags por paquete y propiedad determinista de recursos. Se usa una exclusión distinta de duplicación y se retiene hasta cerrar el flujo. Se mantiene la ruta normal de señal y el formato de mezcla, con una etapa transparente en memoria y sin publicación de muestras. El modo validado requiere orden manual y se deshabilita si no se pueden recibir notificaciones de energía. [Decisión y alternativas](MICROPHONE_RESEARCH.md)
