# Arquitectura

| Proyecto | Responsabilidad | Referencias internas |
| --- | --- | --- |
| AudioControl.App | Ventana, navegación, ViewModel, traducciones, temas y composición en el arranque | Core, Audio, Infrastructure |
| AudioControl.Core | Modelos y contratos de preferencias y dispositivos | Ninguna |
| AudioControl.Audio | Monitor de dispositivos y control de endpoints mediante Core Audio | Core |
| AudioControl.Infrastructure | Preferencias JSON, registro local y resolución local de identidad de procesos | Core |
| AudioControl.Tests | Pruebas de persistencia y registro, monitor y control simulados, y enlaces WPF | Core, Audio, Infrastructure, App |

La vista enlaza propiedades y comandos del ViewModel. El ViewModel depende del contrato de preferencias y recibe una acción para aplicar el tema. App compone ambos al arrancar. La navegación alterna entre Inicio y Preferencias. Los archivos RESX contienen las cadenas, con español como idioma de reserva. Los diccionarios WPF exponen las mismas claves en ambos temas.

### Monitor de dispositivos

App crea un `AudioDeviceMonitor` y conecta su diagnóstico con el registro local. Un consumidor único procesa solicitudes de actualización en un trabajador MTA. Las notificaciones de topología, propiedades, roles predeterminados, volumen y silencio se reducen a señales en un canal acotado. Los callbacks regresan inmediatamente. La lectura y la liberación de COM ocurren en el trabajador.

El adaptador obtiene los roles por dirección para Console, Multimedia y Communications. Enumera todos los estados de Windows y asocia los roles por identificador opaco del endpoint. Activa `IAudioEndpointVolume` sólo para endpoints activos. Los datos no disponibles se representan como valores ausentes. Si una lectura falla de forma parcial, los datos disponibles se conservan. Se reintenta a los cinco segundos cuando hay errores recuperables o falla una suscripción. Una enumeración completa fallida vuelve a crear el origen en el próximo intento.

El adaptador conserva sólo el enumerador y las interfaces de volumen de endpoints activos. Libera las colecciones, dispositivos, almacenes de propiedades, variantes e identificadores nativos tras leerlos. Ante cambios de topología libera y reconstruye las suscripciones de volumen. Al cerrar la ventana se cancela la observación, se espera al trabajador y se liberan las suscripciones antes de cerrar.

El ViewModel recibe instantáneas de Core mediante el Dispatcher de WPF. Conserva una instancia de tarjeta editable por ID activo. La salida multimedia destacada y su tarjeta individual comparten esa instancia. Las tarjetas inactivas sólo muestran datos.

### Control de endpoints

Core expone `IAudioEndpointControl`, independiente de COM. El controlador de Audio serializa las escrituras en el grupo de hilos, abre una sesión COM breve por petición, relee el ajuste, comprueba que el endpoint sigue activo antes de llamar a Windows y libera la sesión. Volumen y silencio son operaciones independientes. Se omiten escrituras si el valor efectivo ya coincide con el solicitado.

La tarjeta conserva el último valor seleccionado mientras el usuario ajusta el deslizador. Espera 120 ms desde el último cambio antes de enviarlo. Si hay una petición en curso, la última selección reemplaza a las intermedias que aún no se enviaron. Al cerrar normalmente, la ventana espera los ajustes pendientes de los endpoints que siguen activos. Al desaparecer un endpoint, se cancela su edición pendiente.

El botón de silencio alterna el estado que devuelve Core Audio al ejecutar la operación, dentro del mismo bloqueo que protege la escritura. La tarjeta aplica el resultado salvo que haya observado un cambio del silencio durante la operación. Las instantáneas de otros datos no invalidan ese resultado. La tarjeta bloquea pulsaciones duplicadas mientras espera la respuesta.

El monitor y el controlador comparten un GUID de contexto. El callback reconoce las notificaciones propias y la escritura solicita una lectura explícita. Las notificaciones externas siguen actualizando la lista. Los enlaces de WPF aplican las instantáneas como cambios de presentación. Las operaciones de Windows parten de interacciones del usuario.

### Dispositivos predeterminados

Core define `IDefaultAudioDeviceControl` y los resultados por rol. Audio abre una sesión COM por operación y serializa las solicitudes. `PrivateEndpointPolicy` es el único componente que invoca IPolicyConfig. La sesión pública de MMDevice valida el estado y la dirección del destino, consulta los roles y vuelve a leer los resultados después de la última escritura solicitada. Una confirmación exige coincidencia con el destino y un intento sin error. Se informa el resultado de cada rol y no se ejecutan reversiones.

App comprueba la capacidad mediante activación COM en segundo plano. Los selectores sólo ofrecen endpoints activos y muestran las instantáneas verificadas por el monitor. La notificación de Windows y una actualización explícita al terminar la operación mantienen la vista sincronizada. Las selecciones de volumen y silencio conservan su servicio actual. La alternativa oficial se abre con `ms-settings:sound` y queda disponible si la capacidad privada falla.

### Sesiones del Mezclador

El monitor de endpoints entrega los IDs de las salidas activas a un monitor de sesiones independiente. Éste conserva un administrador por salida y observadores por instancia. El trabajador MTA registra las notificaciones antes de enumerar, activa su entrega con `GetCount` y combina las referencias de la enumeración con las recibidas en `OnSessionCreated`. La cola acotada retiene un AddRef por referencia aceptada. El trabajador consume y libera esas referencias. Una saturación solicita reenumeración.

Los eventos de sesión señalan sólo los cambios. El trabajador relee las propiedades cambiadas, observa cierres de procesos cuando tiene permiso y libera manejadores y suscripciones de sesiones retiradas. Al quitar una salida o cerrar, cancela sus suscripciones, drena las referencias pendientes y libera COM. La actualización manual reenumera y reintenta suscripciones fallidas. El medidor obtiene picos cada 125 ms mientras Mezclador está visible. Sus muestras no reenumeran sesiones y no se publican de nuevo si el valor permanece igual.

Core agrupa por identidad fiable o por sesión aislada y conserva cada registro individual. Infrastructure consulta el proceso por manejador y aplica una caché FIFO de 64 entradas para presentación, indexada por ruta y fecha de modificación. App renderiza los grupos y aplica el filtro de salida y estado sobre sus sesiones. El Dispatcher recibe las instantáneas y las muestras separadamente por identidad del inventario.

### Preferencias

El almacén escribe un temporal en el mismo directorio, vacía el flujo y reemplaza el JSON. Las instancias concurrentes guardan instantáneas completas y prevalece la última escritura que tenga éxito. Un fallo de guardado deja la selección anterior activa y muestra un mensaje. Un fallo de lectura usa valores por defecto y conserva el archivo para diagnóstico.
