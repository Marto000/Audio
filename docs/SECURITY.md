# Seguridad y privacidad

AudioControl funciona con los permisos del usuario. La fase 1B usa interfaces documentadas, abre los almacenes de propiedades en modo de lectura y limita las escrituras a nivel de volumen y silencio de dispositivos activos. La aplicación escribe estos valores cuando el usuario acciona un control. El arranque, la navegación y las notificaciones externas sólo consultan. Los volúmenes y estados de silencio no se guardan ni se restauran. La elección del dispositivo predeterminado sigue bajo control de Windows.

Los nombres, identificadores y estados permanecen en la instantánea de memoria que consume la interfaz. El registro usa códigos de operación y error, sin datos de endpoints. La aplicación funciona sin red, telemetría ni captura de audio. La restauración de dependencias es una operación de desarrollo independiente.

Las preferencias usan los permisos heredados del directorio local del usuario. El registro contiene fecha UTC, operación interna, tipo de excepción y HRESULT. Se rota a partir de 256 KiB y se guarda una generación anterior. Si el directorio de registro no se puede escribir, el código intenta emitir la entrada en la salida de depuración. Las excepciones no controladas se registran y conservan el comportamiento normal de terminación de .NET.

Las pruebas usan directorios temporales con nombres únicos. Antes de distribuir, revisa los avisos de licencia, el resultado de auditoría de NuGet y qué datos añade cada fase.
