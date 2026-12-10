# Seguridad y privacidad

AudioControl ejecuta la fase 0 con los permisos del usuario. La aplicación no solicita elevación, no realiza llamadas de red y no toca los dispositivos, el registro de Windows ni el inicio automático. La restauración de dependencias es una operación de desarrollo independiente.

Las preferencias usan los permisos heredados del directorio local del usuario. El registro contiene fecha UTC, operación interna, tipo de excepción y HRESULT. Se rota a partir de 256 KiB y se guarda una generación anterior. Si el directorio de registro no se puede escribir, el código intenta emitir la entrada en la salida de depuración. Las excepciones no controladas se registran y conservan el comportamiento normal de terminación de .NET.

Las pruebas usan directorios temporales con nombres únicos. Antes de distribuir, revisa los avisos de licencia, el resultado de auditoría de NuGet y qué datos añade cada fase.
