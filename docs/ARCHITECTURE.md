# Arquitectura

| Proyecto | Responsabilidad | Referencias internas |
| --- | --- | --- |
| AudioControl.App | Ventana, navegación, ViewModel, traducciones, temas y composición en el arranque | Core, Audio, Infrastructure |
| AudioControl.Core | Modelos y contratos de preferencias y dispositivos | Ninguna |
| AudioControl.Audio | Adaptador de lectura Core Audio y monitor de dispositivos | Core |
| AudioControl.Infrastructure | Preferencias JSON y registro local rotativo | Core |
| AudioControl.Tests | Pruebas de persistencia y registro y del monitor con un origen simulado | Core, Audio, Infrastructure |

La vista enlaza propiedades y comandos del ViewModel. El ViewModel depende del contrato de preferencias y recibe una acción para aplicar el tema. App compone ambos al arrancar. La navegación alterna entre Inicio y Preferencias. Los archivos RESX contienen las cadenas, con español como idioma de reserva. Los diccionarios WPF exponen las mismas claves en ambos temas.

### Monitor de dispositivos

App crea un `AudioDeviceMonitor` y conecta su diagnóstico con el registro local. Un consumidor único procesa solicitudes de actualización en un trabajador MTA. Las notificaciones de topología, propiedades, roles predeterminados, volumen y silencio se reducen a señales en un canal acotado. Los callbacks regresan inmediatamente. La lectura y la liberación de COM ocurren en el trabajador.

El adaptador obtiene los roles por dirección para Console, Multimedia y Communications. Enumera todos los estados de Windows y asocia los roles por identificador opaco del endpoint. Activa `IAudioEndpointVolume` sólo para endpoints activos. Los datos no disponibles se representan como valores ausentes. Si una lectura falla de forma parcial, los datos disponibles se conservan. Se reintenta a los cinco segundos cuando hay errores recuperables o falla una suscripción. Una enumeración completa fallida vuelve a crear el origen en el próximo intento.

El adaptador conserva sólo el enumerador y las interfaces de volumen de endpoints activos. Libera las colecciones, dispositivos, almacenes de propiedades, variantes e identificadores nativos tras leerlos. Ante cambios de topología libera y reconstruye las suscripciones de volumen. Al cerrar la ventana se cancela la observación, se espera al trabajador y se liberan las suscripciones antes de cerrar.

El ViewModel recibe instantáneas de Core mediante el Dispatcher de WPF. Separa entradas y salidas, prioriza roles predeterminados y agrupa los endpoints inactivos. Las tarjetas muestran datos de solo lectura.

### Preferencias

El almacén escribe un temporal en el mismo directorio, vacía el flujo y reemplaza el JSON. Las instancias concurrentes guardan instantáneas completas y prevalece la última escritura que tenga éxito. Un fallo de guardado deja la selección anterior activa y muestra un mensaje. Un fallo de lectura usa valores por defecto y conserva el archivo para diagnóstico.
