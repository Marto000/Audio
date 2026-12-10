# Investigación de salida por aplicación en Windows 11

## Alcance de 2C.1

La prueba de concepto es un ejecutable de diagnóstico separado de AudioControl. Separa la activación del contrato privado, la consulta de preferencias y la observación de endpoints de sesión. El acceso privado se limita al getter contrastado. Las funciones de escritura y borrado quedan fuera del ejecutable.

## Contratos estudiados

| Superficie | Capacidad y límite |
| --- | --- |
| Core Audio | `IAudioSessionManager2`, `IAudioSessionControl2` e `ISimpleAudioVolume` permiten observar sesiones y controlar volumen o silencio. Una sesión observada pertenece al endpoint por el que fue enumerada. |
| MMDevice | `IMMDeviceEnumerator` enumera y consulta endpoints, roles y cambios. `IMMDevice::Activate` obtiene un servicio de un endpoint. El contrato de enumeración carece de un setter de política por aplicación. |
| WASAPI y política pública | Un cliente puede abrir sus propios flujos en un endpoint explícito o seguir el predeterminado. `IAudioClient2.SetClientProperties` configura propiedades del flujo del cliente, como la categoría. El sistema decide políticas de recursos y trata por separado la selección del endpoint y la transición de flujos abiertos. |
| WinRT | `MediaDevice` expone dispositivos predeterminados y cambios. `AudioGraph.CreateDeviceOutputNodeAsync` permite usar un dispositivo seleccionado dentro del grafo propio. Las categorías de render y los roles ayudan a seleccionar el dispositivo predeterminado. |
| Configuración de Windows | `ms-settings:apps-volume` abre el mezclador oficial. El usuario elige la salida por aplicación y puede volver a «Predeterminado». |

La revisión de estos contratos públicos y de las superficies públicas de política y categorías de audio no encontró una API documentada para imponer de forma persistente el endpoint de render a otro proceso. El enlace oficial queda disponible sin depender de una interfaz privada. [MMDevice](https://learn.microsoft.com/windows/win32/coreaudio/mmdevice-api) · [WASAPI](https://learn.microsoft.com/windows/win32/coreaudio/wasapi) · [Sesiones](https://learn.microsoft.com/windows/win32/coreaudio/audio-sessions) · [WinRT MediaDevice](https://learn.microsoft.com/uwp/api/windows.media.devices.mediadevice) · [AudioGraph](https://learn.microsoft.com/en-us/uwp/api/windows.media.audio.audiograph.createdeviceoutputnodeasync) · [URI de Configuración](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings-app)

## Interfaz privada y ABI

La clase WinRT observada es `Windows.Media.Internal.AudioPolicyConfig`. EarTrumpet la activa pasando el IID a `RoGetActivationFactory`. Su árbol distingue una variante desde 21H2 y una anterior. Ambas referencias declaran `IInspectable` y 19 entradas privadas previas a los tres métodos de política. El ordinal es base cero e incluye las seis entradas de `IUnknown` e `IInspectable`. Sólo se usa el getter, corroborado en otra referencia con acceso explícito a la tabla. [Variante moderna](https://raw.githubusercontent.com/File-New-Project/EarTrumpet/master/EarTrumpet/Interop/MMDeviceAPI/IAudioPolicyConfigFactoryVariantFor21H2.cs) · [Variante anterior](https://raw.githubusercontent.com/File-New-Project/EarTrumpet/master/EarTrumpet/Interop/MMDeviceAPI/IAudioPolicyConfigFactoryVariantForDownlevel.cs) · [Activación](https://raw.githubusercontent.com/File-New-Project/EarTrumpet/master/EarTrumpet/Interop/Helpers/AudioPolicyConfigFactoryImplFor21H2.cs) · [Contraste de ordinales](https://github.com/karumommik/TaskbarAudioSwitcher)

| Variante | IID |
| --- | --- |
| Moderna, a partir de 21H2 según la referencia | `AB3D4648-E242-459F-B02F-541C70306324` |
| Anterior | `2A59116D-6C4F-45E0-A74F-707E3FEF9258` |

| Orden | Contrato observado |
| --- | --- |
| 0–2 | `QueryInterface`, `AddRef`, `Release` |
| 3–5 | `GetIids`, `GetRuntimeClassName`, `GetTrustLevel` |
| 6–9 | Alta y baja de eventos de contexto de volumen, seguidas de alta y baja de eventos de timbre/vibración. |
| 10–16 | Ganancia de grupo por ID (set/get), grupos por endpoint (activo/lista), contexto de volumen actual, silencio de grupo (set/get). |
| 17–24 | Timbre/vibración (set/get), aplicación de chat preferida (set/reset/get), lista de aplicaciones de chat y alta/baja de evento de contexto de chat. |
| 25 | Setter. `HRESULT`, `this`, PID `UINT32`, dirección y rol `int32`, `HSTRING` de entrada por valor. |
| 26 | Getter. `HRESULT`, `this`, PID `UINT32`, dirección y rol `int32`, `HSTRING*` de salida. |
| 27 | Borrado global. `HRESULT` y `this`. Queda excluido de un futuro flujo de restauración individual. |

La prueba usa x64, convención nativa Windows y retorno HRESULT `int32` preservado. Consulta sólo render (`0`) por Console (`0`), Multimedia (`1`) y Communications (`2`). Inicializa WinRT en MTA y ejecuta apertura, lecturas y liberación en el mismo hilo. Equilibra cada inicialización exitosa, incluido `S_FALSE`, con `RoUninitialize`. Ante un fallo de inicialización no invoca la factoría. La cadena de activación se crea y libera como HSTRING. El getter recibe un puntero inicializado a nulo. La cadena devuelta se copia con su longitud y se libera con `WindowsDeleteString` antes de liberar la interfaz. Se conserva el HRESULT y un fallo no se interpreta como «Predeterminado». La afinidad de la interfaz privada es desconocida, por lo que la referencia no cruza hilos ni sale del proceso de diagnóstico. [RoInitialize](https://learn.microsoft.com/windows/win32/api/roapi/nf-roapi-roinitialize) · [RoGetActivationFactory](https://learn.microsoft.com/windows/win32/api/roapi/nf-roapi-rogetactivationfactory) · [HSTRING](https://learn.microsoft.com/windows/win32/winrt/hstring) · [Convención x64](https://learn.microsoft.com/cpp/build/x64-calling-convention)

El setter con HSTRING nulo para quitar un destino individual aparece en experiencias de terceros. La semántica todavía requiere prueba por rol. Fijar el endpoint que actualmente es el predeterminado dejaría una preferencia explícita. El borrado global no es una alternativa a la restauración de una aplicación. [Evidencia de terceros sobre restauración](https://github.com/File-New-Project/EarTrumpet/discussions/1543)

## Contrato de escritura contrastado para 2C.2

El enlace experimental usa el IID moderno `AB3D4648-E242-459F-B02F-541C70306324`, slot 25, retorno HRESULT firmado de 32 bits, puntero de instancia, PID sin signo de 32 bits, dirección y rol de 32 bits y HSTRING de entrada por valor. Se usa `eRender` y sólo se aceptan Console y Multimedia. La referencia de EarTrumpet y las implementaciones independientes coinciden en el ordinal y en la ruta de interfaz de render, formada por el prefijo MMDevice, el identificador de endpoint y el GUID de interfaz de render. El caso Predeterminado pasa HSTRING nulo para borrar la preferencia del rol; el comportamiento exacto del setter queda pendiente de prueba física en esta compilación. El HSTRING explícito se crea y libera en el mismo hilo MTA, junto con la referencia WinRT. La habilitación queda limitada a Windows 11 x64 26300.10248 y al IID moderno. [Declaración de EarTrumpet](https://raw.githubusercontent.com/File-New-Project/EarTrumpet/master/EarTrumpet/Interop/MMDeviceAPI/IAudioPolicyConfigFactoryVariantFor21H2.cs) · [Contraste de ordinales y formato](https://github.com/karumommik/TaskbarAudioSwitcher) · [Restauración individual observada](https://github.com/File-New-Project/EarTrumpet/discussions/1543) · [HSTRING](https://learn.microsoft.com/windows/win32/winrt/hstring)

## Fuentes y licencias

- Microsoft Learn documenta las APIs públicas, el ABI de Windows y las compilaciones de Windows 11. Se enlaza la documentación. No se distribuye código de sus ejemplos.
- EarTrumpet tiene licencia MIT con exclusiones declaradas. Se usaron su IID, orden y firmas como referencias de ABI. El código local de activación, lectura y liberación es propio. [Licencia](https://github.com/File-New-Project/EarTrumpet/blob/master/LICENSE)
- TaskbarAudioSwitcher corrobora los ordinales por observación y el formato de la ruta MMDevice. Su licencia se limita al uso personal no comercial. SoundSwitch usa GPLv3. SoundVolumeView es freeware con exclusión de redistribución como parte de un producto comercial. Se consultó documentación pública de estas herramientas como evidencia técnica, sin incorporar sus implementaciones, paquetes ni binarios. [Licencia de TaskbarAudioSwitcher](https://raw.githubusercontent.com/karumommik/TaskbarAudioSwitcher/main/LICENSE) · [Licencia de SoundSwitch](https://github.com/Belphemur/SoundSwitch/blob/dev/README.md#license-gplv3) · [SoundVolumeView y su licencia](https://www.nirsoft.net/utils/sound_volume_view.html#license)

## Compatibilidad de Windows 11

Corte de la investigación del 10 de diciembre de 2026. **Verificada** significa que el getter devolvió resultados en esta fase y en esa revisión concreta. **Referencia** identifica documentación o comportamiento de terceros. **Estimada** requiere prueba en hardware. **Desconocida** indica que falta evidencia suficiente. La disponibilidad del IID se registra por separado de la consulta. [Información oficial de versiones y revisiones](https://learn.microsoft.com/windows/release-health/windows11-release-information)

| Windows 11 | Evidencia para política privada y decisión de la prueba |
| --- | --- |
| 26H2 x64, 26300.10248, Home | **Verificada para activación y consulta, incluida una asignación explícita de Chrome.** El propietario confirmó persistencia tras reiniciar y restauración desde Configuración. El propietario verificó en 2C.2 la escritura privada y la restauración en Chrome. |
| 26H2 x64, otras revisiones de 26300 | **Estimada** la presencia de la variante moderna. Se permite detectar el IID y la consulta queda desactivada. Un número base compartido no garantiza el ABI. |
| 25H2 x64, 26200 | **Estimada** la presencia de la variante moderna por la referencia 21H2 y el mantenimiento compartido. El getter requiere comprobación en una revisión concreta. |
| 24H2 x64, 26100, incluido LTSC 2024 | **Estimada** como en 25H2. Verificar por edición y revisión. |
| 23H2 x64, 22631 | **Referencia** de selección de variante posterior a 21H2. Considerar sólo ediciones que sigan en soporte. Consulta y escrituras sin verificar. |
| 21H2/22H2, 22000/22621 | **Referencia histórica** para la variante moderna. Fuera de la validación comercial actual. |
| 26H1, 28000, ARM64 y canales experimentales | ABI privado **desconocido** para el producto. Fuera de la consulta habilitada de 2C.1. |

## Resultado físico de la prueba de concepto

`AudioControl.RoutingProbe` se ejecutó como proceso independiente en Windows 11 x64 26H2 26300.10248. El modo predeterminado detectó y liberó las factorías. `--query` habilitó el getter únicamente para esa revisión x64 y el IID moderno. Para verificar la revisión se lee el valor de versión `UBR` de Windows. La prueba no lee ni modifica políticas en el registro.

| Comprobación | Resultado |
| --- | --- |
| Inicialización MTA | `0x00000001` (`S_FALSE`, WinRT ya inicializado). Se equilibró la llamada con `RoUninitialize`. |
| Factoría moderna | `0x00000000` (`S_OK`). |
| Factoría anterior | `0x80004002` (`E_NOINTERFACE`). |
| Consulta | 5 candidatos. Se consultaron 3 candidatos en los 3 roles, para un total de 9 devoluciones `S_OK` con HSTRING vacío. La sonda presenta estos resultados como «Predeterminado» para el rol consultado. |
| Cobertura | Parcial. Un candidato inaccesible y Sonidos del sistema se excluyeron de las llamadas. |
| Endpoint observado | Una aplicación Win32 tenía sesión activa. Su endpoint coincidía con los predeterminados Console y Multimedia y difería del de Communications. Core Audio no entrega aquí el rol efectivo del flujo, por lo que la diferencia no prueba un desvío de la política. |
| Estados con asignación | En la muestra inicial no apareció una asignación explícita ni un candidato con flujos activos en más de un endpoint. La comprobación posterior de Chrome confirmó una asignación explícita en Consola y Multimedia. La simulación cubre destinos desconectados, desconocidos o distintos de la observación. |

En modo agregado la consola muestra el HRESULT y el rol, el tipo de candidatura, el estado observado y su recuento. En modo detallado sólo se imprimen a petición los datos de identificación descritos abajo. El diagnóstico carece de almacenamiento de historiales. El código mantiene la salida configurada separada de las sesiones que observa en ese instante. Si no puede interpretar el identificador o el inventario es incompleto, informa «Desconocida» en los casos en que el destino no puede resolverse. Los IDs MMDevice se comparan como opacos. La ruta de interfaz de render conocida se desenvuelve conservando el identificador que contiene. [Cadenas de endpoint](https://learn.microsoft.com/windows/win32/coreaudio/endpoint-id-strings)

## Ampliación del diagnóstico y contraste físico

Ejecuta `dotnet run --project AudioControl.RoutingProbe -c Release --no-build --no-restore -- --query --verbose`. El detalle se imprime sólo en consola. Incluye nombre base del ejecutable, PID, tipo de candidato, tipo del proceso reportado cuando hay identidad de paquete o AUMID, nombre completo del paquete, AUMID, nombres de salidas observadas en sesiones activas y resultado por rol. `ConfiguredOutput` muestra el destino explícito resuelto y `RoleDefaultOutput` el endpoint predeterminado usado en la comparación. `ProcessHRESULT` identifica un fallo del sondeo de proceso y `HRESULT` identifica el resultado nativo del getter por rol. `NotQueried` y HRESULT vacío indican que el getter quedó fuera de esa comprobación. La opción de diagnóstico agregado conserva la salida sin PIDs, nombres ni dispositivos. El ejecutable no escribe registros. Para mantener los datos locales y efímeros, evita redirigir o exportar la salida detallada.

| Caso | Evidencia |
| --- | --- |
| Chrome | El usuario confirmó que la preferencia de salida se conservó tras cerrar completamente los procesos y reabrir el navegador. Consola y Multimedia devolvieron `Assigned / Matches`; Comunicaciones permaneció en `Default`. El propietario confirmó persistencia también tras reiniciar Windows. Restauró desde Configuración y comprobó `Default` en Consola y Multimedia, la recuperación de la salida general y que Wallpaper Engine mantuvo su salida independiente. La identidad persistente exacta no está determinada. |
| Reproductor multimedia de Windows | En la repetición de solo lectura, el PID informado correspondía a `Microsoft.Media.Player.exe`, con paquete de la familia `Microsoft.ZuneMusic` y AUMID disponible. El monitor indicó sesión multiproceso y el detalle devolvió `Unattributed / Ambiguous`, motivo `MultiProcessSession` y metadatos `ReportedPidOnly`. La prueba omitió el getter de los tres roles. |
| Xbox | La aplicación empaquetada identificada como `XboxPcApp.exe` devolvió `Default / NoActiveSession` en los tres roles. En esa instantánea no había una sesión activa atribuida a ese PID. |
| Control de acceso | Otro candidato sin atribuir devolvió `ProcessInaccessible` y `ProcessHRESULT=0x80070005`. Se omitieron las tres consultas. |

`IAudioSessionControl2.GetProcessId` puede indicar una sesión que abarca varios procesos y devolver sólo el PID de quien la creó inicialmente. Las APIs de paquete y AUMID describen el proceso examinado. Que devuelvan metadatos para ese PID no identifica a todos los participantes ni demuestra qué proceso mantiene un flujo concreto o cuál es el actor adecuado para la política. Windows documenta modelos empaquetados con audio de fondo en uno o dos procesos. Eso explica por qué conviene separar identidad de proceso y atribución de sesión, sin inferir qué arquitectura usa el reproductor a partir de una sola observación. El diagnóstico tampoco infiere identidad de audio por relaciones padre/hijo ni por el nombre del grupo. [GetProcessId y sesiones multiproceso](https://learn.microsoft.com/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessioncontrol2-getprocessid) · [Audio en segundo plano](https://learn.microsoft.com/windows/uwp/audio-video-camera/background-audio) · [GetPackageFullName](https://learn.microsoft.com/windows/win32/api/appmodel/nf-appmodel-getpackagefullname)

El sondeo captura la creación, la identidad y el estado del proceso mediante un mismo manejador Win32 de consulta limitada y sincronización. Contrasta la marca de creación obtenida al observar la sesión y la verifica antes y después de cada consulta, sin conservar resultados anteriores si el PID cambia o el proceso termina durante el candidato. Los motivos de exclusión distinguen sesión multiproceso, ausencia de observación o de identidad, host compartido sin AUMID observado, identidades contradictorias, proceso inaccesible, finalizado o sustituido y los casos sin PID o de sonidos del sistema. El detalle de un PID sin observación verificable sólo describe el proceso reportado, nunca la propiedad de la sesión. Core Audio no entrega una marca de creación del proceso asociado a una sesión antigua, así que una reutilización anterior a la primera observación no se puede descartar de forma absoluta.

## Identidad de aplicaciones y persistencia

El PID es el argumento **de consulta** del contrato privado. La identidad persistente interna de Windows **queda indeterminada**. La reapertura de Chrome confirma persistencia para ese caso y la consulta posterior vuelve a localizar la preferencia con procesos nuevos. Esa evidencia no identifica la clave exacta que Windows conserva. Que una herramienta acepte un nombre de ejecutable como entrada sólo demuestra cómo localiza un proceso. Los candidatos razonables son la identidad de paquete y aplicación para procesos empaquetados y una identidad de aplicación o de ejecución para Win32. La clave AUMID/ruta de 2A identifica grupos de presentación. La política puede resolver una identidad distinta. [AppUserModelID](https://learn.microsoft.com/windows/win32/shell/appids) · [GetApplicationUserModelId](https://learn.microsoft.com/windows/win32/api/appmodel/nf-appmodel-getapplicationusermodelid) · [GetPackageFamilyName](https://learn.microsoft.com/windows/win32/api/appmodel/nf-appmodel-getpackagefamilyname) · [Selección por PID o ejecutable en una herramienta de referencia](https://www.nirsoft.net/utils/sound_volume_view.html)

| Clase | Evidencia y decisión |
| --- | --- |
| Win32 tradicional | Lectura física de dos procesos atribuidos por ejecutable, tres roles cada uno. Ningún destino explícito observado. Rutas diferentes y dos instancias del mismo ejecutable requieren pruebas independientes. |
| Empaquetada con AUMID | Una consulta física por rol de un proceso con AUMID y presencia de familia de paquete confirmada. La familia puede incluir varias aplicaciones. La identidad persistente exacta queda sin comprobar. |
| AUMID sin paquete confirmado | Investigar AppUserModelID de ventana y proceso por separado. La lectura física de esta clase queda pendiente. |
| Navegador multiproceso | El PID reportado puede ser distinto del de la ventana. Chrome conserva una asignación explícita al reabrirse en la prueba del usuario. La relación exacta entre procesos de ventana y audio sigue por separar. Las sesiones de atribución ambigua se descartan. |
| Varias sesiones o salidas | La sonda agrupa observaciones por PID vigente para evitar consultas duplicadas. Conserva el conjunto de endpoints activos. Una política por rol y varias salidas efectivas pueden coexistir. El caso multiendpoint tiene cobertura simulada. |
| Proceso inaccesible, finalizado o PID reutilizado | Se omite la consulta cuando el proceso es inaccesible o la marca de creación ya no coincide. Si cambia durante la consulta se descarta el resultado. Una sesión observada por primera vez después de una reutilización de PID sigue siendo potencialmente ambigua. |
| Sonidos del sistema | Se identificaron físicamente y quedaron excluidos del getter. La asignación por proceso no representa al grupo de sonidos del sistema. |

Windows ofrece una preferencia persistente cuyo ciclo de vida se debe comprobar por aplicación, cuenta, dirección y rol. Los roles cuentan como tres observaciones distintas, aunque una interfaz de usuario muestre una sola selección. Probar reapertura de aplicación con otro PID y reinicio de Windows sin otro cambio de política. Si desaparece la salida o cambia la predeterminada general, volver a leer la política y el destino efectivo por separado. Comprobar si reaparece la asignación al reconectar el mismo dispositivo. Un identificador inválido puede producir un error, una preferencia aún presente o una resolución diferente según Windows y el cliente. Estas situaciones se mantuvieron sin cambios en el equipo durante 2C.1.

## Flujos en ejecución y experiencia de usuario

El comportamiento depende de cómo se abrió el flujo. Windows puede cambiar ciertos flujos que siguen una ruta predeterminada. Un cliente WASAPI directo puede tener que responder a notificaciones y reabrir el flujo. Elegir un dispositivo explícito desde la propia aplicación puede conservar el endpoint anterior. Los procesos multisesión pueden mover unos flujos y mantener otros. Un valor confirmado por la consulta significa «preferencia configurada». La observación de una sesión activa en el destino se informa por separado. Si aparecen varios destinos, falta señal o no hay sesión activa, la interfaz futura conservará ese estado y podrá indicar que reanudar, reiniciar la reproducción o reabrir la aplicación puede ser necesario. [Cambio de flujos](https://learn.microsoft.com/windows/win32/coreaudio/stream-routing) · [Selección de endpoint](https://learn.microsoft.com/windows/win32/coreaudio/getting-the-default-device-endpoint-for-stream-routing)

## Diseño propuesto para 2C.2

- Mantener un contrato Core independiente de Windows para disponibilidad, identidad, roles solicitados y resultado. Expresar capacidad no disponible, error de activación, interfaz detectada sin ABI comprobada, aplicación incompatible, identidad ambigua y cobertura parcial. El estado de la política puede ser predeterminado, explícito, explícito con salida ausente, desconocido o error. La observación de sesiones conserva varios endpoints cuando corresponda.
- Mantener WinRT y COM en un adaptador privado y un proceso auxiliar limitado por tiempo, iniciado por una acción explícita. La GUI consume DTO con resultados y sigue funcionando si falla, se bloquea o se cierra el auxiliar. La prueba actual acota la captura de inventario y se ejecuta en su propio proceso. Una llamada nativa en curso carece de cancelación administrada garantizada.
- Habilitar capacidad por arquitectura, revisión e IID comprobados. Validar PID y creación antes y después de consultar cada rol. Mantener incompletas las identidades de procesos compartidos o protegidos. Usar agrupación de 2A en la presentación y consultar el proceso adecuado por separado.
- Brindar **Abrir mezclador de volumen de Windows** con `ms-settings:apps-volume` como acción explícita en los casos sin soporte, con errores o con identidad ambigua. El lanzador sólo entrega el URI al shell. La prueba usa `--open-settings`, independiente de la capacidad privada, y tiene cobertura automatizada con un lanzador simulado.
- Cuando se autoricen escrituras, verificar primero una asignación preexistente hecha en Configuración de Windows y contrastar el getter con la selección mostrada. Exigir restauración individual verificable y resultado por rol antes de exponer escritura experimental. Un código de éxito de la llamada, una preferencia confirmada y el endpoint efectivo son tres etapas distintas.
- AudioControl mantendría diagnóstico local de operación, código y versión, sin historial ni copia persistente de las políticas de Windows. Mantener la alternativa oficial habilitada incluso si se retira la capacidad privada tras una actualización.

## Procedimiento físico futuro sujeto a autorización

1. Anotar la salida general, los roles y las preferencias originales. Elegir dos endpoints disponibles, una aplicación Win32, una empaquetada y un navegador. Usar reproducción de prueba a nivel bajo y pinchar en la interfaz oficial sólo durante una prueba autorizada.
2. Registrar el getter con el estado inicial. Configurar una salida explícita desde Windows. Comparar política por rol, endpoint efectivo de los flujos que ya existían, nuevos flujos en el mismo proceso y flujos tras reapertura. Repetir con una aplicación que elige su propio endpoint.
3. Probar dos instancias y varios procesos de audio, dos aplicaciones del mismo paquete si están disponibles y la terminación de un proceso. Confirmar que no se dirige ninguna acción a un PID reasignado. Verificar recarga tras reiniciar Windows y persistencia por cuenta.
4. Desconectar y reconectar un destino prescindible. Cambiar el predeterminado general en la prueba autorizada. Comparar las lecturas Console, Multimedia y Communications y la observación de sesiones. Restaurar manualmente los valores originales. Verificar que «Predeterminado» sigue cambios posteriores de la salida general y que otras aplicaciones conservan sus preferencias.
5. Repetir en las revisiones x64 de Windows que se pretenda soportar, desde el formato de distribución elegido y como usuario estándar. Probar denegaciones, timeout del auxiliar y acceso a la alternativa oficial. Evaluar la escritura privada sólo después de confirmar el caso explícito y su restitución por la ruta oficial.

## Implementación experimental de 2C.2

El auxiliar usa las mismas rutinas de lectura e inventario de RoutingProbe. En tres procesos accesibles de Chrome, la consulta pública devolvió ausencia de identidad de paquete y AUMID (`15700` y `15703`). La muestra de audio de esta entrega no contenía una sesión Chrome elegible. Para Chrome, el auxiliar valida la identidad Win32 comprobada, su creación, la huella de ejecutable y la instancia de audio. Se exige un único proceso de audio observado del grupo. La comunicación se realiza por stdin/stdout local y el proceso tiene plazo y terminación vinculada al anfitrión. La preferencia que leyó Mezclador se compara con la vigente antes de escribir. Tras la operación se verifican Console y Multimedia por separado. Un HRESULT de error sigue visible en el resultado aunque la lectura posterior registre un cambio. Un destino común de ambos roles no implica que Windows traslade inmediatamente los flujos que ya estaban abiertos.

El proceso auxiliar puede fallar si un cambio de Windows rompe el ABI. La escritura experimental exige la revisión y el IID ya identificados, una sesión de prueba activada explícitamente y el mando **Aplicar prueba**. La ausencia de atomicidad entre Windows y aplicaciones externas deja una ventana entre la última lectura y cada setter. Tras un error o timeout se vuelve a consultar y se usa Configuración para recuperar la preferencia, sin reintentos automáticos. El propietario confirmó las 15 pruebas físicas de 2C.2 en 26300.10248 x64, incluida escritura en Chrome, restitución a Predeterminado, conservación de roles, volumen y silencio, exclusión de incompatibles, alternativa oficial, cierre del auxiliar y arranque sin escrituras. [Procedimiento físico](../README.md#procedimiento-de-validación-física-del-setter-2c2)

## Riesgos y decisión

**B. Parcialmente viable.** El getter moderno funciona en una revisión física x64 para preferencias vacías y para la asignación explícita de Chrome confirmada por el usuario. Existe una alternativa pública. La restauración con el setter privado quedó verificada para Chrome en esa revisión. Quedan por validar la identidad persistente exacta, el alcance entre procesos y los casos de asignación explícita en aplicaciones empaquetadas. Una llamada contra otra ABI puede terminar el proceso. La compatibilidad técnica de un paquete y la aceptación en un canal comercial requieren verificación separada. Cada revisión del sistema puede exigir revisar el permiso de uso de la integración experimental o desactivarla. La recomendación para una eventual 2C.2 es ampliar la verificación cruzada a más aplicaciones y revisiones, comprobar el retorno a «Predeterminado» por rol y mantener las escrituras privadas fuera hasta cerrar esas incógnitas.
