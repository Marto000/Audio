# Arquitectura

| Proyecto | Responsabilidad | Referencias internas |
| --- | --- | --- |
| AudioControl.App | Ventana, navegación, ViewModel, traducciones, temas y composición en el arranque | Core, Audio, Infrastructure |
| AudioControl.Core | Modelos y contratos de preferencias, dispositivos y sesiones | Ninguna |
| AudioControl.Audio | Monitorización y control de endpoints y sesiones mediante Core Audio | Core |
| AudioControl.Infrastructure | Preferencias JSON, registro local y resolución local de identidad de procesos | Core |
| AudioControl.Tests | Pruebas de persistencia y registro, monitor y control simulados, y enlaces WPF | Core, Audio, Infrastructure, App |

La vista enlaza propiedades y comandos del ViewModel. El ViewModel depende del contrato de preferencias y recibe una acción para aplicar el tema. App compone ambos al arrancar. La navegación alterna entre Inicio, Mezclador y Preferencias. Los archivos RESX contienen las cadenas, con español como idioma de reserva. Los diccionarios WPF exponen las mismas claves en ambos temas.

### Monitor de dispositivos

App crea un `AudioDeviceMonitor` y conecta su diagnóstico con el registro local. Un consumidor único procesa solicitudes de actualización en un trabajador MTA. Las notificaciones de topología, propiedades, roles predeterminados, volumen y silencio se reducen a señales en un canal acotado. Los callbacks regresan inmediatamente. La lectura y la liberación de COM ocurren en el trabajador.

El adaptador obtiene los roles por dirección para Console, Multimedia y Communications. Enumera todos los estados de Windows y asocia los roles por identificador opaco del endpoint. Activa `IAudioEndpointVolume` sólo para endpoints activos. Los datos no disponibles se representan como valores ausentes. Si una lectura falla de forma parcial, los datos disponibles se conservan. Se reintenta a los cinco segundos cuando hay errores recuperables o falla una suscripción. Una enumeración completa fallida vuelve a crear el origen en el próximo intento.

El adaptador conserva sólo el enumerador y las interfaces de volumen de endpoints activos. Libera las colecciones, dispositivos, almacenes de propiedades, variantes e identificadores nativos tras leerlos. Ante cambios de topología libera y reconstruye las suscripciones de volumen. Al cerrar la ventana se cancela la observación, se espera al trabajador y se liberan las suscripciones antes de cerrar.

El ViewModel recibe instantáneas de Core mediante el Dispatcher de WPF. Conserva una instancia de tarjeta editable por ID activo. La salida multimedia destacada y su tarjeta individual comparten esa instancia. Las tarjetas inactivas sólo muestran datos.

### Control de endpoints

Core expone `IAudioEndpointControl`, independiente de COM. El controlador de Audio serializa las escrituras en el grupo de hilos, abre una sesión COM breve por petición, relee el ajuste, comprueba que el endpoint sigue activo antes de llamar a Windows y libera la sesión. Volumen y silencio son operaciones independientes. Se omiten escrituras si el valor efectivo ya coincide con el solicitado.

La tarjeta conserva el último valor seleccionado mientras el usuario ajusta el deslizador. El primer cambio abre un intervalo de 18 ms a prioridad de entrada. Los siguientes sustituyen el valor sin reiniciar el reloj. El deslizador captura el ratón y calcula la posición sobre el recorrido útil del pulgar. Si hay una petición en curso, la última selección reemplaza a las intermedias que aún no se enviaron. Al cerrar normalmente, la ventana espera los ajustes pendientes de los endpoints que siguen activos. Al desaparecer un endpoint, se cancela su edición pendiente.

El botón de silencio alterna el estado que devuelve Core Audio al ejecutar la operación, dentro del mismo bloqueo que protege la escritura. La tarjeta aplica el resultado salvo que haya observado un cambio del silencio durante la operación. Las instantáneas de otros datos no invalidan ese resultado. La tarjeta ignora pulsaciones duplicadas sin deshabilitar el botón enfocado. Los cambios de nivel o silencio conservan las colecciones. Los cambios estructurales actualizan las filas activas, grupos y sesiones por identidad.

El monitor y el controlador comparten un GUID de contexto. El callback reconoce las notificaciones propias y el controlador relee el ajuste de inmediato. Para niveles locales, el monitor agrupa la enumeración completa hasta 100 ms después de la última escritura. Las notificaciones externas siguen actualizando la lista. Los enlaces de WPF aplican las instantáneas como cambios de presentación. Las operaciones de Windows parten de interacciones del usuario.

### Dispositivos predeterminados

Core define `IDefaultAudioDeviceControl` y los resultados por rol. Audio abre una sesión COM por operación y serializa las solicitudes. `PrivateEndpointPolicy` es el único componente que invoca IPolicyConfig. La sesión pública de MMDevice valida el estado y la dirección del destino, consulta los roles y vuelve a leer los resultados después de la última escritura solicitada. Una confirmación exige coincidencia con el destino y un intento sin error. Se informa el resultado de cada rol y no se ejecutan reversiones.

App comprueba la capacidad mediante activación COM en segundo plano. Los selectores sólo ofrecen endpoints activos y muestran las instantáneas verificadas por el monitor. La notificación de Windows y una actualización explícita al terminar la operación mantienen la vista sincronizada. Las selecciones de volumen y silencio conservan su servicio actual. La alternativa oficial se abre con `ms-settings:sound` y queda disponible si la capacidad privada falla.

### Sesiones del Mezclador

El monitor de endpoints entrega los IDs de las salidas activas a un monitor de sesiones independiente. Éste conserva un administrador por salida y observadores por instancia. El trabajador MTA registra las notificaciones antes de enumerar, activa su entrega con `GetCount` y combina las referencias de la enumeración con las recibidas en `OnSessionCreated`. La cola acotada retiene un AddRef por referencia aceptada. El trabajador consume y libera esas referencias. Una saturación solicita reenumeración.

Los eventos de sesión señalan sólo los cambios. El trabajador relee las propiedades cambiadas, observa cierres de procesos cuando tiene permiso y libera manejadores y suscripciones de sesiones retiradas. Al quitar una salida o cerrar, cancela sus suscripciones, drena las referencias pendientes y libera COM. La actualización manual reenumera y reintenta suscripciones fallidas. Desde 9G, el trabajador arranca antes de aceptar operaciones bajo el mismo bloqueo. Si el inventario es parcial, programa un reintento único a cinco segundos que se cancela tras una lectura correcta. El medidor deja al menos 125 ms entre lecturas, se detiene sin sesiones, al minimizar o al ocultar y se reactiva con el primer inventario útil. Sus muestras no reenumeran sesiones y no se publican de nuevo si el valor permanece igual.

Core agrupa por identidad fiable o por sesión aislada y conserva cada registro individual. Infrastructure consulta el proceso por manejador y aplica una caché FIFO de 64 entradas para presentación, indexada por ruta y fecha de modificación. App renderiza los grupos y aplica el filtro de salida y estado sobre sus sesiones. El Dispatcher recibe las instantáneas y las muestras separadamente por identidad del inventario.

### Presentación y cierre en 9G

Inicio y Ultra reciben máximos por salida en un diccionario reutilizado. Mezclador recorre las sesiones del grupo por índice y actualiza las filas solo cuando se muestran. La búsqueda puede mostrar ambas superficies. Diagnóstico conserva acceso a los picos sin repintar las filas ocultas. La plantilla de los medidores evita animación continua. Las vistas secundarias se materializan mediante plantillas WPF al navegar y mantienen el estado en sus modelos de vista.

La edición pública omite la creación de los motores experimentales, el catálogo de captura por proceso y el canal de diagnóstico de duplicación. En desarrollo, la falta de notificaciones de energía impide iniciar las capturas correspondientes. El cierre detiene los medidores, invalida el diagnóstico y libera por separado los atajos y la bandeja antes de esperar a los servicios. Los temporizadores de actividad no se rearman durante el cierre. La salida completa el canal y espera al escritor cuando existe.

### Control del Mezclador

`IAudioSessionControl` admite una instancia individual o el conjunto fijo de instancias de un grupo. Cada destino incluye endpoint, clave de instancia y un identificador de observación nuevo por cada referencia vigilada. El origen resuelve la misma observación en la tabla de suscripciones y vuelve a comprobar disponibilidad antes del setter. Las operaciones de sesiones individuales y de grupos pasan por la misma cola del trabajador MTA. Las escrituras y verificaciones usan las referencias COM del monitor.

Una operación de volumen modifica sólo el escalar de sesión. El silencio se decide leyendo el estado efectivo de los destinos dentro de la operación serializada. Se comprueba cada escritura y se vuelven a leer ambas propiedades de todos los destinos tras el último intento. El resultado identifica cambios confirmados, valores ya coincidentes, sesiones no disponibles, errores y estados no confirmados. Un fallo parcial deja visibles los valores efectivos que Windows permita consultar.

El callback distingue el GUID propio de la observación. Los setters marcan sus sesiones para relectura y los eventos externos siguen marcándolas aunque lleguen durante una escritura. Las confirmaciones y las instantáneas de observación comparten una revisión creciente asignada por el trabajador. WPF descarta instantáneas anteriores a la última revisión aplicada. Esto protege el botón de reactivación de la carrera de 1B.1 y conserva los cambios externos posteriores.

El ViewModel agrupa cambios de deslizador en intervalos de 18 ms y fija los destinos al capturar el ratón. Si la escritura anterior sigue activa al vencer el intervalo, solo conserva el valor más reciente para enviarlo al terminar. Si se usa otro control o cambia un filtro, envía primero el ajuste pendiente con su alcance original. En el cierre normal espera los ajustes ya solicitados. Reutiliza las filas, los iconos y las colecciones cuando cambia únicamente el estado efectivo. Los estados de volumen y silencio del grupo se calculan sobre sus sesiones visibles compatibles a la precisión mostrada.

### Investigación de enrutamiento por aplicación

`AudioControl.RoutingProbe` es un ejecutable de diagnóstico de 2C.1 independiente de la aplicación WPF. Depende de Audio, Core e Infrastructure para tomar una instantánea de solo lectura y reutiliza el inventario de sesiones y su atribución. App no referencia ni inicia el diagnóstico. En el ejecutable, un contrato de consulta separa capacidad y resultado, la instancia WinRT se abre y libera síncronamente en el mismo hilo MTA, y el inventario COM conserva sus trabajadores y su ciclo de vida actuales.

La política consultada, el rol y la observación del endpoint activo se representan por separado. La reutilización de PID se comprueba por la marca de creación obtenida con un manejador de proceso de consulta limitada. Si el proceso cambia durante las consultas por rol, se descarta la atribución del candidato y sus resultados anteriores. El detalle de consola muestra por separado la identidad del proceso reportado y el motivo por el que quedó excluido de la consulta. La alternativa oficial abre el mezclador de Windows con una acción explícita. El diseño y las condiciones del servicio auxiliar se detallan en la [investigación de enrutamiento](AUDIO_ROUTING_RESEARCH.md).

### Enrutamiento experimental de 2C.2

Core define la solicitud y el resultado por rol. La identidad incluye PID, instante de creación, huella de la identidad de ejecutable y una instancia de sesión. El ViewModel determina el alcance con todas las sesiones del grupo, incluso si hay filtros. La selección de la interfaz es un borrador hasta la acción explícita. Los resultados del auxiliar se mantienen separados de las instantáneas de volumen y medidores. Se descartan respuestas si, mientras estaban pendientes, cambia el proceso al que pertenecía la tarjeta.

App lanza el mismo ejecutable de RoutingProbe en modo auxiliar interno. Cada solicitud usa dos tuberías estándar locales con JSON limitado a 16 384 caracteres. El proyecto App sólo incorpora sus archivos de ejecución, sin cargar su ensamblado. Un Job Object con cierre por última referencia vincula la vida del hijo a App, también en caso de timeout o terminación de App. El proceso espera la solicitud antes de tocar COM. El cliente serializa las solicitudes, impone un plazo de ocho segundos y cierra el auxiliar al cancelar o cerrar.

El auxiliar comparte el inventario, la normalización de endpoints, el sondeo de identidad y la factoría con 2C.1. El auxiliar exige orden explícita, revisión x64 e IID exactos, una observación compatible de Chrome Win32 y una política anterior legible. Desde 9C se verifican antes de cada setter el conjunto de sesiones, la continuidad del proceso, el estado del destino y la lectura vigente de ambos roles. El cierre vuelve a leer ambos roles y obtiene una observación independiente del flujo. La API nativa y la política externa no ofrecen un bloqueo transaccional conjunto. Se conservan los efectos parciales y el usuario puede recuperar su preferencia desde Windows.

### Persistencia y compatibilidad de enrutamiento en 2C.3

La escritura experimental ordinaria está autorizada para el único producto y entorno validados. La aplicación conserva el argumento de prueba y exige una acción explícita para escribir. La desactivación local prevalece sobre cualquiera de los modos. El auxiliar comprueba la revisión, la arquitectura y el IID antes de habilitar capacidades. Para distinguir Chrome de otros Win32 se combina la evidencia de identidad con el producto observado. Otros Win32 atribuibles pueden consultar el getter en la revisión probada. Un candidato empaquetado o ambiguo conserva el acceso a la ruta oficial.

El inventario MMDevice de todos los estados alimenta la presentación de una preferencia que Windows devuelva. Sólo los endpoints activos son destinos seleccionables. Las opciones de enrutamiento se construyen únicamente cuando el auxiliar confirma capacidad de escritura experimental. El estado de política confirmado no lo sobrescribe una instantánea del monitor. Las observaciones de salida efectiva posteriores usan la revisión de inventario y se muestran separadas. La actividad compartida del mezclador excluye escrituras durante una duplicación o aplicación de perfil y protege también el sentido inverso. Windows mantiene las asignaciones entre ejecuciones. La aplicación vuelve a determinar la identidad al consultar y compara la política fresca antes de cada intento de escritura.

### Duplicación de audio en 3A

Core expone la operación, la configuración, los estados y las métricas sin referencias a Windows. Audio separa el ciclo de vida, la interfaz WASAPI y la conversión PCM con cola fija. Un trabajador se encarga de abrir, usar y liberar COM. Captura en loopback compartido desde una salida y renderiza en modo compartido hacia una salida distinta, con ganancia interna de 0,10. El mutex de sesión limita la operación a un par de endpoints.

App mantiene la selección y estado en un ViewModel independiente. Reutiliza el inventario de salidas y sólo consulta las instantáneas agregadas del motor. El modo ordinario muestra la sección deshabilitada, y el argumento de validación requiere además un inicio explícito. El cierre de App espera la parada del motor. No se conectan preferencias, enrutamiento privado ni mandos de volumen a este flujo. [Motor y protocolo de validación](AUDIO_DUPLICATION_ENGINE.md)

### Duplicación multidispositivo en 3B

Una captura WASAPI Loopback distribuye cada paquete PCM a la conversión y cola acotada de hasta cuatro destinos. Cada render dispone de un trabajador COM independiente. El productor y cada consumidor coordinan exclusivamente el acceso a su cola en memoria. Las operaciones WASAPI quedan fuera de ese bloqueo. El contrato publica estados, errores y métricas por destino y admite parada individual.

El fallo de un destino se aísla. El fallo del origen o la terminación de todas las copias detiene la captura y libera los trabajadores. El mutex se mantiene durante todo el desmontaje. La interfaz prepara la selección con el motor detenido y conserva el modo explícito de validación. [Arquitectura de duplicación](AUDIO_DUPLICATION_ENGINE.md)

### Volumen digital de las copias en 3C

Core modela cada ajuste como un porcentaje y un estado de silencio actualizados atómicamente. La solicitud pasa un control general y un control por destino. App los mantiene en memoria de ventana para permitir la preparación y la edición en directo. El motor conserva las referencias mientras dura la operación. Cada render lee los dos ajustes al preparar un bloque.

El trabajador de salida conserva una rampa por destino y multiplica las muestras justo al extraerlas de su cola, antes de codificarlas en el formato de render. El capturador entrega las mismas muestras de origen a todos los consumidores y el almacenamiento PCM conserva el presupuesto de 3B. Las actualizaciones de volumen no toman el bloqueo de la cola ni invocan WASAPI. [Ganancia digital](AUDIO_DUPLICATION_ENGINE.md#ganancia-digital-en-3c)

### Sincronización de las copias en 3D

La captura observa las marcas de sus paquetes y los renders consultan su reloj de flujo. Se comparan pendientes sobre QPC y se publica la confianza de cada estimación. Cada trabajador de salida regula su propia cola y actualiza la fase de su conversor con una corrección limitada. Si se pierde la referencia de reloj, la ocupación mantiene el control. El retardo fijo añadido amplía el prellenado y el almacenamiento solamente para el destino elegido. Las operaciones de Windows conservan la afinidad a sus trabajadores. [Modelo temporal](AUDIO_SYNCHRONIZATION.md)

### Origen por aplicación en 3E

Duplicación elige entre el adaptador MMDevice y el adaptador público Process Loopback. El Mezclador publica el inventario de solo lectura y reutiliza sus identidades y presentaciones. La validación en Windows conserva un manejador con el PID y la creación esperados, comprueba el parentesco y detecta rutas originales conocidas en los destinos. Un callback COM completa la activación asíncrona y el motor de 3D reutiliza el flujo para el reparto PCM. [Contratos y compatibilidad](APPLICATION_AUDIO_DUPLICATION.md)

### Preferencias

El almacén escribe un temporal en el mismo directorio, vacía el flujo y reemplaza el JSON. Las instancias concurrentes guardan instantáneas completas y prevalece la última escritura que tenga éxito. Un fallo de guardado deja la selección anterior activa y muestra un mensaje. Un fallo de lectura usa valores por defecto y conserva el archivo para diagnóstico.

## Duplicación y sincronización en 9A y 9B

Los dos orígenes comparten el lector de paquetes, la espera por evento de WASAPI y el reparto acotado a cuatro trabajadores. Cada render conserva su cola y corrección de ritmo. Core mantiene los contratos previos. La presentación consulta instantáneas y separa ajustes profesionales de diagnóstico técnico. La distribución pública sigue bloqueando la activación antes de componer los servicios. [Motor](AUDIO_DUPLICATION_ENGINE.md) · [Sincronización](AUDIO_SYNCHRONIZATION.md) · [Evidencia de 9AB](AUDIO_RESILIENCE.md#verificación-conjunta-9a-y-9b)

## Supervisión de duplicación en 3F

Core expone instantáneas de estado, motivo, fallo y disponibilidad de inicio. Audio serializa el ciclo de vida, aísla los trabajadores de render y conserva el mutex mientras haya trabajo nativo pendiente. App recibe las notificaciones de energía y usa MVVM para mostrar la recuperación. Infrastructure rota los diagnósticos técnicos que recibe a través de una cola acotada. [Arquitectura de recuperación](AUDIO_RESILIENCE.md)

## Captura de micrófono en 4A

Core define la captura, el formato, los estados y las métricas. Audio mantiene un trabajador WASAPI compartido por eventos, un búfer de un paquete y exclusión propia por sesión de Windows. La etapa de medición es transparente. App usa las instantáneas de inventario existentes y muestra métricas sin recibir PCM. La separación del adaptador y del supervisor permite simular la captura y coexistir con el motor de duplicación. [Arquitectura de micrófono](MICROPHONE_CAPTURE.md)

4B–4D incorporan una cadena administrada propiedad del trabajador, con un snapshot de parámetros por paquete, estado local por etapa y resultados de entrada y salida independientes. El camino de captura y el formato de mezcla de 4A se conservan. [Orden y métricas de procesamiento](MICROPHONE_PROCESSING.md)

9D separa la continuidad del reloj WASAPI de la cadena por trama. El estimador de actividad se puede sustituir al construir la cadena y recibe umbral, mantenimiento y reinicios. Para 9E y 9F se mantienen los límites actuales de propiedad, formato, memoria y cancelación. Una etapa con ventanas o referencias adicionales deberá declarar su memoria y retardo antes de integrarse. El único dato de procesamiento que puede salir de la sesión hacia las preferencias es una copia explícita de parámetros en un perfil. Ningún atajo recupera esa copia.
