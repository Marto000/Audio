# Seguridad y privacidad

AudioControl funciona con los permisos del usuario. La fase 1A consulta Core Audio mediante interfaces documentadas y abre los almacenes de propiedades en modo de lectura. Las llamadas de volumen consultan nivel y silencio y administran notificaciones. El código de la fase carece de llamadas que cambien volumen, silencio, dispositivos predeterminados o configuración del sistema.

Los nombres, identificadores y estados permanecen en la instantánea de memoria que consume la interfaz. El registro usa códigos de operación y error, sin datos de endpoints. La aplicación funciona sin red, telemetría ni captura de audio. La restauración de dependencias es una operación de desarrollo independiente.

Las preferencias usan los permisos heredados del directorio local del usuario. El registro contiene fecha UTC, operación interna, tipo de excepción y HRESULT. Se rota a partir de 256 KiB y se guarda una generación anterior. Si el directorio de registro no se puede escribir, el código intenta emitir la entrada en la salida de depuración. Las excepciones no controladas se registran y conservan el comportamiento normal de terminación de .NET.

Las pruebas usan directorios temporales con nombres únicos. Antes de distribuir, revisa los avisos de licencia, el resultado de auditoría de NuGet y qué datos añade cada fase.
