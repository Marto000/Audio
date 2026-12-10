# Decisiones

- Se usa SLNX y se compila la aplicación para x64. Core no depende de WPF, Windows ni NAudio.
- App compone el arranque explícitamente. Las preferencias por usuario se guardan en LocalAppData y se aplican tras guardarlas.
- La fase 1A observa endpoints con APIs documentadas de Core Audio. Usa un trabajador MTA, notificaciones y una consulta periódica de respaldo si alguna lectura o suscripción falla.
- Los roles Console, Multimedia y Communications se consultan individualmente por sentido y pueden coincidir en el mismo endpoint. El ID de endpoint se trata como opaco. Es persistente entre reinicios ordinarios, pero puede cambiar si se reinstala el controlador o el dispositivo reaparece como otra instancia. [Roles de dispositivo](https://learn.microsoft.com/windows/win32/coreaudio/device-roles) · [Identificadores de endpoint](https://learn.microsoft.com/windows/win32/coreaudio/endpoint-id-strings)

## Volumen y silencio en 1B

El volumen usa el escalar documentado de `IAudioEndpointVolume` de 0 a 1 y se presenta como un porcentaje entero entre 0 y 100. El controlador puede cuantizar el nivel al paso más cercano. La reactivación usa `SetMute(false)`, preservando el nivel actual. El porcentaje de endpoint y el de cada sesión del mezclador son ajustes distintos. En modo exclusivo, el efecto depende de que el dispositivo disponga de control físico o dependa de la ruta de volumen de software. [SetMasterVolumeLevelScalar](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nf-endpointvolume-iaudioendpointvolume-setmastervolumelevelscalar) · [Controles de volumen del endpoint](https://learn.microsoft.com/windows/win32/coreaudio/endpoint-volume-controls)

El escritor recibe el ID al que el usuario dirigió la edición, incluso si cambia el predeterminado durante el gesto. Se comprueba de nuevo que ese ID siga activo antes de la escritura. Una desconexión entre la última comprobación y la llamada puede invalidar el endpoint. En ese caso se muestra el error y se consulta el inventario, sin reenviar la escritura a otro endpoint. La interfaz deshabilita cada operación si falta su lectura o si el controlador rechaza esa operación por incompatibilidad.

## Dispositivo predeterminado

`IMMDeviceEnumerator` permite enumerar, recuperar el predeterminado y suscribirse a cambios. Su contrato público no ofrece un método para establecer el predeterminado global. La alternativa con soporte es que el usuario seleccione la entrada o salida desde Configuración de sonido, o los roles disponibles desde el panel de sonido clásico. Una fase posterior podría abrir Configuración mediante el URI documentado `ms-settings:sound`. Para reproducir o grabar audio propio, un cliente WASAPI puede abrir explícitamente un endpoint mediante su ID sin afectar al predeterminado del sistema. [IMMDeviceEnumerator](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-immdeviceenumerator) · [Selección predeterminada de Windows](https://learn.microsoft.com/windows-hardware/drivers/audio/default-audio-endpoint-selection) · [URI de Configuración](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings-app)

`IPolicyConfig.SetDefaultEndpoint` aparece en ejemplos comunitarios. La interfaz carece de un contrato público del SDK para esta operación. Una actualización de Windows puede alterar su disponibilidad, ABI o comportamiento por rol. Interactuar con una variante de la interfaz con una firma incorrecta también puede terminar el proceso. La recomendación para la fase siguiente es diseñar primero el flujo soportado por Windows y decidir por separado cualquier excepción a la política de APIs documentadas. [Discusión comunitaria de IPolicyConfig](https://learn.microsoft.com/en-us/answers/questions/226483/set-active-audio-endpoint)

## Salida por aplicación

Windows permite que el usuario elija la salida de una aplicación desde el mezclador de volumen (`ms-settings:apps-volume`). El contrato público de MMDevice y WASAPI permite abrir un endpoint para flujos propios, y los controles documentados de sesión manejan volumen y silencio. No se encontró una API pública equivalente para imponer de forma persistente el endpoint de un proceso ajeno. Las opciones soportadas que quedan por evaluar son abrir el mezclador de Windows o que la aplicación de origen seleccione su propio dispositivo. Enrutar copias por captura loopback sería procesamiento adicional y mantendría la reproducción original. [Mezclador de Windows](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings-app) · [Selección de endpoint para un flujo](https://learn.microsoft.com/windows/win32/coreaudio/getting-the-default-device-endpoint-for-stream-routing) · [Sesiones de audio](https://learn.microsoft.com/windows/win32/coreaudio/audio-sessions)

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

Quedan por decidir el alcance de 1B, la política de selección de dispositivos en futuras fases y el formato de distribución.
