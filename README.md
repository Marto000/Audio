# AudioControl

Aplicación de escritorio propietaria para Windows 11 x64. **Inicio** permite cambiar la entrada y la salida principales, elegir dispositivos de comunicaciones y gestionar roles individuales. Conserva el control de volumen y silencio de las entradas y salidas activas compatibles. Los dispositivos inactivos están en secciones desplegables. El modo Desarrollador muestra los identificadores de Windows.

## Candidata local 1.0.0-rc.6B · Gaming

Extrae cada ZIP de `artifacts/distribution` en una carpeta distinta. Cierra la otra copia. En PowerShell, desde la raíz de la carpeta extraída, inicia la edición elegida.

| ZIP | Inicio |
| --- | --- |
| `AudioControl-1.0.0-rc.6B-win-x64.zip` | `.\app\AudioControl.App.exe` |
| `AudioControl-1.0.0-rc.6B-validation-win-x64.zip` | `.\app\AudioControl.App.exe --validate-experimental` |

La segunda edición mantiene perfiles y preferencias independientes en `%LOCALAPPDATA%\AudioControl.Validation` y omite el inicio automático. Sin argumentos no habilita experimentos. Puedes habilitar solo uno con `--validate-routing`, `--validate-duplication` o `--validate-microphone`. Tienen prioridad `--disable-routing`, `--disable-duplication` y `--disable-microphone`. El micrófono requiere inicio manual. Consulta [Gaming y recuperación de foco](docs/RC6A.md), [ensayo de ruido](docs/VOICE_ISOLATION_RESEARCH.md) y [sincronización de eco](docs/MICROPHONE_ECHO.md).

La candidata de Windows 11 x64 está preparada para el [bloque 10](docs/RELEASE_VALIDATION.md). Sigue sin firma ni autorización de publicación. Mantiene Marco premium, los dos idiomas, los temas y los tres modos y formatos. Las vistas secundarias se crean al abrirlas. Inicio y Mezclador actualizan solo sus medidores visibles. Las preferencias y los perfiles se conservan fuera del directorio instalado.

Consulta las [mediciones y el protocolo de videojuegos](docs/PERFORMANCE.md). La CPU visible bajó en el ensayo con nueve sesiones. La memoria en segundo plano supera el objetivo. La auditoría externa de NuGet de los seis proyectos quedó registrada en A1. La [campaña física](docs/RELEASE_VALIDATION.md) sigue abierta.

## Personalización y volumen · bloque 8

En **Preferencias** elige el tema claro, oscuro o según Windows. La selección de modo se guarda localmente y es independiente del formato de la ventana.

- **Básico** muestra los selectores principales, el volumen, el silencio, la búsqueda y el acceso a perfiles guardados.
- **Profesional** añade la personalización, los dispositivos inactivos, la edición de perfiles, los roles individuales, los filtros, el control por sesión y las herramientas disponibles en la edición actual.
- **Desarrollador** añade identificadores y la sección **Diagnóstico**. Al abrirla o pulsar **Actualizar diagnóstico**, AudioControl consulta el formato de mezcla y los periodos del motor de los dispositivos activos. Describe las sesiones, los errores y los datos disponibles de los flujos existentes. Un periodo del motor no equivale a la latencia de reproducción. La cola estimada se identifica aparte de las mediciones. Cuando falta un dato se indica como no disponible. El modo no inicia capturas ni habilita funciones experimentales. **Copiar información técnica** copia la instantánea al portapapeles. Revisa los nombres e identificadores antes de compartirlos.

La identidad oficial **A3.2 Marco premium** usa `principal.ico` en el ejecutable, la ventana y la barra de tareas. Para crear un acceso directo, selecciona `AudioControl.App.exe` como destino y conserva su icono predeterminado (índice 0). Los ICO y los SVG originales están en [AudioControl.App/Branding](AudioControl.App/Branding). El paquete incluye el icono principal y ambas variantes de bandeja.

Para recuperar la ventana, busca el marco con cinco barras en el área de notificación de Windows, incluidos los iconos ocultos. El símbolo se muestra claro sobre la bandeja oscura y oscuro sobre la clara, independientemente del tema de AudioControl. Pulsa una vez, haz doble clic o usa su menú **Mostrar AudioControl**. También puedes enfocar la bandeja con **Win + B**, seleccionar el icono con las flechas y pulsar Intro.

**Gaming** se abre y se cierra con **Ctrl+Alt+A**. **Escape** cierra el panel. En Configuración puedes cambiar el atajo, la esquina y la opacidad. Las aplicaciones aparecen al detectar señal y permanecen diez segundos tras la última lectura positiva. La pantalla completa exclusiva puede ocultar la superposición.

SalvaOídos está desactivado inicialmente. En Configuración puedes activarlo para ajustar una vez al 20 % las sesiones de aplicación nuevas identificadas por Windows mientras AudioControl está en ejecución. Respeta el bloqueo y el límite de volumen. No garantiza protección auditiva.

El botón de menú pliega la barra lateral. **Compacto** muestra los dispositivos favoritos activos y visibles con sus controles esenciales. **Ultracompacto** conserva la salida multimedia, sus controles y el cambio entre favoritas. Usa **Completo** para volver. Puedes mantener la ventana siempre visible. Al cerrar se recuerdan posición, tamaño y maximización. Al volver se ajustan al área de trabajo y la escala disponibles.

- En una tarjeta, abre **Personalizar** o usa el menú contextual. El alias conserva el original como referencia. Elige un icono interno y una posición de 1 a 9999, o bien 0 para el orden automático. Usa **Ctrl + F** para buscar dispositivos y aplicaciones por nombre o alias y **Esc** para limpiar.
- Marca dispositivos como favoritos. **Siguiente salida favorita** recorre las salidas activas y visibles en su orden y solicita los roles principales. **Mostrar ocultos** permite recuperar una tarjeta con **Volver a mostrar**. Ocultar solo afecta al inventario y los selectores de Inicio. Se mantienen los nombres de las selecciones reales y las referencias en otras herramientas.
- **Ctrl + rueda** cambia el volumen en dos puntos sobre el deslizador. Sin Ctrl se conserva el desplazamiento. Los grupos con niveles mixtos requieren elegir primero un valor explícito.
- **Bloquear volumen** impide ajustes de nivel en AudioControl. El silencio manual permanece disponible. Perfiles y atajos omiten los dispositivos que requieren ajustar el nivel para evitar reactivarlos sin confirmarlo. El máximo acota los niveles solicitados, incluso en perfiles, atajos y mezclador. Al bajarlo se ajustan las ganancias locales de duplicación. No se corrigen continuamente los valores de Windows y se muestra el nivel real aunque supere el máximo. El límite no proporciona protección auditiva.
- **Preferencias → Restablecer de fábrica** devuelve el español, tema claro, modo básico, ventana completa y valores iniciales de personalización y volumen de la aplicación. La casilla de eliminación de perfiles está desmarcada. Revisa el resumen y confirma o cancela. Al confirmar se retira el inicio automático de esta copia y se cierra AudioControl, incluida cualquier captura. Ábrelo de nuevo. Los registros y la configuración de audio de Windows se conservan.
- **Restablecer apariencia** devuelve el tema al de Windows, la ventana al formato completo y el modo a básico. Quita alias, iconos personalizados, favoritos, orden y ocultación. Conserva idioma, perfiles, atajos, bloqueo, máximo y sonido.

La configuración anterior se lee con valores predeterminados para los nuevos campos y se amplía al guardar. Los dispositivos se asocian al identificador de Windows. Las aplicaciones usan una huella SHA-256 del identificador de aplicación o de la ruta local normalizada. Los sonidos del sistema forman un grupo propio. Los grupos sin identidad estable no admiten personalización. Un cambio de identidad requiere personalizar de nuevo. No se hacen correspondencias por nombre ni por PID.

Usa **Tab** para enfocar los controles. En un deslizador, las flechas cambian el volumen en un punto y **Re Pág**/**Av Pág** en cinco. Activa los botones de silencio con **Espacio**. El nivel cambia durante el arrastre, incluso fuera de la barra. Suelta el botón o pulsa **Esc** para terminar. La lista refleja las notificaciones de Windows y **Actualizar** vuelve a consultar los dispositivos.

**Salida principal** y **Micrófono principal** solicitan juntos los roles Consola y Multimedia. Los selectores de comunicaciones y **Roles individuales** operan sobre un solo rol. En una tarjeta de salida activa, **Usar como salida principal** aplica ambos roles con una pulsación. Los encabezados muestran los dispositivos que informa Windows. Si los roles principales apuntan a dispositivos distintos, aparecen ambos.

El cambio directo usa la interfaz privada IPolicyConfig, que Windows puede modificar o retirar. Si el cambio directo no está disponible o falla, **Configuración de sonido de Windows** abre la página oficial. Los controles de volumen y silencio siguen disponibles.

**Mezclador** muestra las sesiones de reproducción de todas las salidas activas compatibles. En Profesional puedes buscar por aplicación o PID, filtrar por salida y estado y desplegar cada grupo para ver sus sesiones. Desarrollador muestra los identificadores. Los deslizadores y botones ajustan el volumen de sesión de 0 a 100 % y el silencio. El botón de nivel máximo aplica el porcentaje configurado. Silenciar y reactivar conservan el volumen. Despliega **Detalles de sesiones** para editar cada sesión por separado. Una sesión activa puede permanecer sin señal. El medidor muestra el pico normalizado cuando Windows lo ofrece. En Inicio y en formato ultracompacto se muestra el mayor pico disponible entre las sesiones de cada salida. La medición se suspende al ocultar o minimizar la ventana y al salir de las vistas con medidores o diagnóstico.

Los valores de un grupo se muestran como **mixtos** cuando difieren entre sus sesiones compatibles. En ese caso el deslizador no muestra un nivel común hasta que elijas uno. El grupo reactiva si todas las sesiones que admiten la operación están silenciadas. En los demás casos, silencia las sesiones que admiten la operación. Puedes dirigir el ajuste a varias salidas a la vez. Con filtros de salida o de estado, el control afecta sólo a las sesiones visibles y compatibles, tal como indica la tarjeta. El conjunto de sesiones se fija al solicitar el ajuste. Windows puede recordar los valores de una sesión y heredarlos al volver a abrirla. Los cambios externos se reflejan automáticamente. [Sesiones de audio de Windows](https://learn.microsoft.com/windows/win32/coreaudio/audio-sessions) Si parte de la operación falla, la tarjeta informa cuántos resultados confirmó Windows y los detalles muestran los estados efectivos disponibles.

## Desarrollo

Requisitos: Windows 11 x64, SDK de .NET 10 y runtime de escritorio de .NET 10 x64. La CLI de .NET es suficiente. La primera restauración requiere acceso a NuGet o una caché con todos los paquetes.

```powershell
dotnet restore AudioControl.slnx --locked-mode --packages ./artifacts/nuget
dotnet build AudioControl.slnx -c Release --no-restore
dotnet test AudioControl.slnx -c Release --no-build --no-restore
dotnet run --project AudioControl.App/AudioControl.App.csproj -c Release --no-build --no-restore
```

En **Preferencias** puedes cambiar el idioma (español o inglés) y el tema (claro, oscuro o según Windows). El cambio se guarda en `%LOCALAPPDATA%\AudioControl\preferences.json`. Los errores se registran en `%LOCALAPPDATA%\AudioControl\logs`. Si las preferencias faltan o no se pueden leer, se usa español y tema claro.

## Verificación

Los scripts PowerShell están en [scripts](scripts). Ejecútalos con la política de ejecución de tu entorno.

```powershell
.\scripts\validar.ps1
.\scripts\validar.ps1 -Filtro 'FullyQualifiedName~Microphone'
.\scripts\auditar.ps1
.\scripts\entrega.ps1
```

La auditoría devuelve 0 si concluye sin hallazgos, 2 si detecta vulnerabilidades y 3 si la cobertura es no concluyente. `entrega.ps1` verifica el parche conjunto y el HEAD esperado por defecto. El propietario puede añadir `-Preparar` para preparar el índice, `-Commit` para crear el commit local o `-Publicar` para publicar una entrega local verificada. La publicación y el commit son acciones explícitas.

La integración continua en un repositorio privado queda pendiente de verificar el saldo incluido y el freno de gasto de la cuenta. GitHub Free publica 12 USD mensuales de cómputo incluido y 0,010 USD por minuto para Windows x64 básico (hasta 1.200 min si todo el saldo se dedica a ese runner), con 500 MB de artefactos y 10 GB de caché por repositorio. La validación local funciona sin esa configuración. [Facturación](https://docs.github.com/en/billing/concepts/product-billing/github-actions) · [Límites de gasto](https://docs.github.com/en/billing/how-tos/set-up-budgets)

Las pruebas de `dotnet test` ejercitan la monitorización y las escrituras con servicios simulados, incluidos los enlaces de las tarjetas WPF. La ejecución automática en hardware real se limita al arranque, la navegación y la observación.

### Prueba manual con hardware

1. Anota el volumen y el silencio iniciales de cada dispositivo que quieras probar. Pausa la reproducción, quítate los auriculares y usa niveles bajos. Para comprobar un cambio basta con elegir un valor próximo al nivel seguro, por ejemplo del 5 % al 7 %. No uses los extremos del deslizador como prueba de sonido.
2. Ajusta la salida multimedia destacada. Comprueba en **Configuración > Sistema > Sonido** el nivel del mismo dispositivo. Repite con las salidas de los monitores y con el receptor CORSAIR en la lista de salidas. En un controlador que aplique pasos discretos, compara el valor efectivo que devuelva Windows.
3. Silencia y reactiva una salida. Verifica que el porcentaje se conserva. Mueve luego el control principal de ese endpoint desde Windows y comprueba la actualización en AudioControl. Usa el volumen del dispositivo en el mezclador, ya que las barras por aplicación corresponden a otra función.
4. Si el micrófono es compatible, cambia unos puntos su nivel desde **Dispositivos de entrada** y compara con las propiedades del mismo micrófono en Windows. Comprueba el silencio si ambos lados exponen ese control.
5. Con un dispositivo externo prescindible, desconéctalo durante un ajuste y comprueba que el control deja de estar disponible, la operación pendiente se descarta o indica el error y los demás dispositivos siguen utilizables. Reconéctalo, espera la notificación y usa **Actualizar** si fuese necesario. Ante un error de acceso o compatibilidad, comprueba el mensaje sin alterar permisos ni controladores.
6. Restaura manualmente los niveles y estados anotados cuando sea seguro. Para completar la validación física pendiente de 1A, comprueba además la reacción a un cambio de rol predeterminado efectuado desde Windows en una sesión autorizada y restáuralo al terminar.

### Validación de la corrección de silencio (1B.1)

Con la reproducción pausada y a un nivel bajo, anota el porcentaje de una salida activa. Pulsa **Silenciar**, comprueba que el botón pasa a **Reactivar sonido** y úsalo para recuperar el sonido. Repite varios ciclos y comprueba que el porcentaje permanece igual. Realiza la misma prueba con un micrófono compatible. Con un dispositivo silenciado desde Windows antes de abrir AudioControl, comprueba que aparece **Reactivar sonido** y que funciona. Puedes contrastar ambos estados cambiando el silencio desde Windows con AudioControl abierto. El usuario confirmó todas las comprobaciones físicas pendientes de 1B y las ocho pruebas manuales de regresión de 1B.1.

### Validación manual de 1C

1. Anota los dispositivos predeterminados y los valores de volumen y silencio antes de empezar. Pon la reproducción en pausa y comprueba que las salidas que usarás tienen niveles seguros.
2. En **Salida principal**, alterna entre LG ULTRAGEAR+ y CORSAIR VIRTUOSO XT. Repite con **Usar como salida principal** en la tarjeta de destino. Comprueba los roles Consola y Multimedia y el dispositivo que muestra **Configuración > Sistema > Sonido**.
3. En **Micrófono principal**, alterna entre los micrófonos activos. Usa los selectores de **Comunicaciones** para elegir una entrada y una salida. Comprueba los roles de comunicaciones en **Más opciones de configuración de sonido**, cuando Windows los muestre. Prueba los roles Consola y Multimedia por separado en **Roles individuales**.
4. Cambia un dispositivo desde Windows y comprueba que los encabezados y tarjetas en AudioControl se actualizan automáticamente. Revisa los niveles y el silencio de los dispositivos originales y nuevos. AudioControl no envía escrituras de volumen ni de silencio durante un cambio de rol.
5. Con un dispositivo externo prescindible, desconéctalo y vuelve a conectarlo. Comprueba que desaparece como candidato y reaparece al activarse. Si una operación coincide con la desconexión, verifica los resultados por rol y el estado efectivo.
6. Reanuda una aplicación de prueba a un nivel seguro y vuelve a cambiar la salida. Algunas aplicaciones conservan el dispositivo anterior hasta reiniciar el flujo de audio o volver a abrirse. Restablece manualmente tus dispositivos preferidos al terminar.

La comprobación automatizada con Windows se limita a activar y liberar COM, consultar los roles y observar la interfaz. El usuario confirmó satisfactoriamente las 13 pruebas físicas de 1C.

### Validación manual de 2A

1. Abre **Mezclador** y prueba el buscador, los filtros y **Actualizar**. Despliega un grupo con varias sesiones y comprueba su salida, PID, estado, volumen y silencio. Las ayudas de las filas muestran los identificadores que devuelve Windows.
2. En una sesión de prueba que controles, abre una aplicación y empieza una reproducción a nivel seguro. Comprueba que aparece por notificación y que el medidor responde. Haz una pausa y observa por separado el estado de sesión y el nivel de señal.
3. Repite con dos aplicaciones y, si están disponibles, dos salidas ya asignadas desde Windows. Comprueba los grupos multisesión y sus estados mixtos. Puedes usar el mezclador de Windows para variar el volumen o el silencio y verificar la sincronización de AudioControl.
4. Cierra la aplicación de prueba y observa la expiración o retirada de la sesión. Desconecta y reconecta una salida prescindible. Comprueba que su lista se retira y vuelve a aparecer según lo que Windows exponga.
5. Cambia a Inicio o minimiza la ventana y vuelve al Mezclador. Los medidores quedan suspendidos fuera de una ventana visible y se reanudan al regresar.

La integración automatizada observa las sesiones ya existentes. El usuario confirmó satisfactoriamente las 15 pruebas físicas de 2A.

### Validación manual de 2B

1. Ejecuta los comandos de **Desarrollo** y abre **Mezclador**. Usa niveles bajos y anota los volúmenes y silencios originales. Prepara Chrome y una segunda aplicación con sesiones visibles. Mantén pausada la reproducción durante los ajustes que no requieran señal.
2. Cambia unos puntos el volumen de Chrome y luego el de la segunda aplicación. Comprueba en **Configuración > Sistema > Sonido > Mezclador de volumen** que ambas mantienen niveles independientes. Verifica que el control general de la salida mantiene su valor.
3. Silencia y reactiva cada aplicación varias veces, también desde un estado inicialmente silenciado en Windows. Comprueba la etiqueta del botón, el estado real y que el porcentaje se conserva. Cambia volumen y silencio desde Windows y observa la actualización automática.
4. Abre **Detalles de sesiones** en un grupo con varias sesiones. Ajusta sólo una hasta observar volumen y silencio mixtos. Comprueba que el botón de grupo silencia todas las seleccionadas y que una segunda pulsación las reactiva. Cambia el volumen del grupo y verifica cada sesión. Repite con dos salidas si ya están disponibles para la aplicación.
5. Activa los filtros de salida y de estado. Comprueba el alcance indicado en la tarjeta e intenta un ajuste de grupo. Verifica que las sesiones fuera del filtro conservan sus valores. Usa también **Tab**, las flechas, **Av Pág**/**Re Pág** y **Espacio**.
6. Con la reproducción pausada y los auriculares quitados, pulsa **Establecer al 100 %** y verifica el porcentaje. Restituye un nivel seguro antes de reanudar. Repite la acción en una sesión individual.
7. Cierra una aplicación mientras ajustas un grupo y desconecta una salida externa prescindible. Comprueba que se retiran los controles no disponibles y que las sesiones que siguen disponibles muestran su estado efectivo. Repite varias aperturas y cierres para observar si crecen sostenidamente la memoria privada o los manejadores.
8. Vuelve a **Inicio**. Comprueba que sus dispositivos y controles siguen disponibles. Restablece manualmente los valores originales anotados cuando sea seguro.

Las escrituras automatizadas usan sesiones simuladas. La integración física automatizada se limita a observar sesiones existentes, navegar, desplegar, actualizar y cerrar la aplicación.

### Resultados de la fase 1B

- Restauración bloqueada y compilación Release correctas. 46 pruebas automatizadas superadas.
- La prueba de arranque en Windows comprobó la salida multimedia destacada, los controles de salida y de micrófono, la navegación y el cierre. Los controles de audio no se accionaron.
- En una prueba separada, el monitor enumeró 101 endpoints y emitió cero instantáneas espontáneas durante 10 segundos en reposo.
- En el mismo equipo, tras 12 segundos de estabilización y con la ventana de Inicio abierta, la muestra de 10 segundos registró 151,5 MiB residentes, 121,4 MiB privados y 0 ms de CPU medidos en 1A. En 1B registró 131,2 MiB residentes, 103,8 MiB privados y 0 ms de CPU medidos. Los valores corresponden a esa muestra.

### Resultados de la fase 1C

- Restauración bloqueada y compilación Release correctas. 76 pruebas automatizadas superadas, incluidas las regresiones de silenciamiento.
- En Windows 11 x64, compilación 26300, el adaptador activó IPolicyConfig y consultó los seis roles de entrada y salida sin escribir ninguna preferencia. El monitor enumeró 101 endpoints y no emitió instantáneas espontáneas en 10 segundos.
- Con Inicio abierto, tras 12 segundos de estabilización y durante 10 segundos de medición, la compilación final registró 144,1 MiB residentes, 109,3 MiB privados y 500 ms de CPU. La referencia de 1B con el mismo procedimiento fue 131,2 MiB residentes, 103,8 MiB privados y 0 ms de CPU medidos. Una primera muestra de 1C registró 169,1 MiB residentes, 132,1 MiB privados y 1.016 ms de CPU. Son muestras puntuales del proceso WPF.

### Resultados de la fase 2A

- Restauración bloqueada y compilación Release correctas. 98 pruebas automatizadas superadas.
- La integración pasiva encontró 13 sesiones en seis salidas activas, agrupadas en seis grupos. Se verificaron los identificadores, volumen, silencio, nombres disponibles, iconos, filtros, actualización manual y cierre. Una sesión preexistente mostró señal.
- Tras 12 segundos de estabilización y durante 10 segundos de medición, Inicio con medidores suspendidos registró 149,6 MiB residentes, 114,0 MiB privados y 0 ms de CPU. Mezclador visible con señal preexistente registró 173,3 MiB residentes, 132,3 MiB privados y 15,6 ms de CPU. La referencia de 1C era 144,1 MiB, 109,3 MiB y 500 ms. Son muestras puntuales. No se interrumpió la reproducción existente para obtener una muestra de silencio del sistema.

### Resultados de la fase 2B

- Restauración bloqueada y compilación Release correctas. 120 pruebas superadas, sin fallos ni omisiones. El usuario confirmó satisfactoriamente las 19 pruebas físicas de 2B.
- En Windows 11 x64, compilación 26300, se observaron seis controles de grupo, siete deslizadores al desplegar los detalles de un grupo y los mismos siete tras actualizar. Se volvió a Inicio y se cerró la aplicación normalmente. Se observó señal preexistente antes y después de la muestra de Mezclador. La comprobación de fugas con ciclos físicos prolongados de sesiones sigue pendiente.
- Tras 12 segundos de estabilización y durante 10 segundos de medición, dos muestras de Inicio registraron 148,8 / 145,9 MiB residentes, 112,5 / 114,0 MiB privados y 0 / 15,6 ms de CPU. Dos muestras de Mezclador con señal preexistente registraron 170,3 / 167,3 MiB residentes, 126,6 / 129,7 MiB privados y 93,8 / 140,6 ms de CPU. La cifra de CPU es el incremento en ese intervalo. La medida de Mezclador sin señal quedó pendiente para evitar modificar la reproducción existente.
- Un cierre durante las mediciones superó la espera inicial de seis segundos y el proceso terminó después. Tres repeticiones de cierre directo desde Mezclador terminaron en 114 a 153 ms.

### Diagnóstico de salida por aplicación (2C.1)

Tras compilar, el ejecutable independiente se puede lanzar en modo de detección, consulta de solo lectura o acceso explícito al mezclador de Windows.

```powershell
dotnet run --project AudioControl.RoutingProbe -c Release --no-build --no-restore
dotnet run --project AudioControl.RoutingProbe -c Release --no-build --no-restore -- --query
dotnet run --project AudioControl.RoutingProbe -c Release --no-build --no-restore -- --query --verbose
dotnet run --project AudioControl.RoutingProbe -c Release --no-build --no-restore -- --open-settings
```

La consulta privada queda habilitada sólo para el IID moderno en Windows 11 x64 26300.10248. Se verificaron nueve consultas exitosas de preferencias vacías. El usuario confirmó también una asignación explícita persistente de Chrome tras cerrarlo y reabrirlo y tras reiniciar Windows. La restauración desde Configuración devolvió Consola y Multimedia a Predeterminado y recuperó la salida general. Wallpaper Engine mantuvo su salida independiente. El modo detallado muestra en consola la atribución por candidato y separa una sesión multiproceso del proceso reportado. Evita redirigir su salida a un archivo. El [informe de investigación](docs/AUDIO_ROUTING_RESEARCH.md) detalla la evidencia, la compatibilidad pendiente y la decisión de viabilidad parcial. La prueba automatizada del acceso oficial usa un lanzador simulado.

Release terminó con 0 errores y 148 pruebas superadas, sin fallos ni omisiones. La restauración bloqueada con la configuración habitual resolvió los paquetes desde caché y advirtió `NU1900` porque la red no pudo obtener datos de vulnerabilidades de NuGet. La repetición de verificación sin auditoría de red en esa invocación compiló con 0 advertencias. La auditoría se volvió a intentar con `dotnet list AudioControl.slnx package --vulnerable --include-transitive --no-restore` y falló porque el entorno denegó el socket a NuGet. El propietario ejecutó externamente `dotnet list AudioControl.slnx package --vulnerable --include-transitive`. Los seis proyectos restauraron y compilaron correctamente y NuGet no informó vulnerabilidades, incluidas las dependencias transitivas.

#### Seguimiento del cierre lento

Se hicieron seis arranques y cierres con audio real en solo lectura. Todos terminaron en **134–197 ms** y el PID dejó de existir en cada cierre. Esto descarta trabajadores del proceso que siguiesen activos después de su terminación en esas seis ejecuciones. El incidente de 2B no se reprodujo.

Cada muestra se tomó tras 12 s de estabilización y durante 10 s de medición. Inicio registró **146,5–146,7 MiB residentes**, **114,3–114,7 MiB privados** y **0 ms de CPU**. Mezclador con señal preexistente antes y después de la muestra registró **169,3–170,0 MiB residentes**, **129,7–130,5 MiB privados** y **78,1–93,8 ms de CPU**. Inicio tenía 22 hilos y 676–677 manejadores y Mezclador 26 hilos y 693–697 manejadores antes del cierre. La comprobación prolongada de recursos COM con aperturas y cierres de sesiones reales y la muestra de Mezclador sin señal siguen pendientes.

### Enrutamiento por aplicación (9C)

En **Mezclador**, **Abrir mezclador de Windows** está disponible en los tres modos y también en la distribución pública. En Ultracompacto vuelve al formato completo para acceder al mezclador.

1. En desarrollo, usa **Profesional** o **Desarrollador** y pulsa **Consultar salida**. La última consulta muestra las preferencias de Consola y Multimedia. **Salida observada** refleja las sesiones activas. Un flujo abierto puede seguir en otro dispositivo y una sesión activa no garantiza sonido audible.
2. Solo para **Chrome de escritorio en Windows 11 x64 26300.10248**, con una identidad de audio inequívoca y la interfaz moderna comprobada, elige una salida activa o **Predeterminado** y pulsa **Aplicar prueba**. Tab desplaza el foco y las flechas cambian la selección sin escribir. Predeterminado quita la preferencia de la aplicación para ambos roles. Windows conserva las preferencias. AudioControl no las incorpora a perfiles ni las reaplica al arrancar.
3. Si la sesión cambia, hay un conflicto o el cambio queda parcial, vuelve a consultar ambos roles. Comprueba el selector de la aplicación y usa el mezclador de Windows para recuperar la salida. No hay reinicios automáticos. Solo podrás aplicar una salida cuando la duplicación esté detenida y haya terminado cualquier aplicación de perfil. Durante el cambio se bloquea el inicio de duplicación y la aplicación de perfiles por botón o atajo.

En Desarrollador, la tarjeta añade recuentos de procesos y sesiones y los HRESULT disponibles por rol. Otras aplicaciones Win32 atribuibles pueden admitir lectura en esa revisión. Los grupos ambiguos, las aplicaciones empaquetadas y las demás revisiones conservan la alternativa oficial. [Compatibilidad, riesgos y evidencia de 9C](docs/AUDIO_ROUTING_RESEARCH.md#consolidación-9c) · [Validación pendiente](docs/RELEASE_VALIDATION.md)

El cierre automatizado de 9C pasó 488 pruebas sin fallos ni omisiones. Release compiló con cero errores y advertencias. La regresión física de 9C queda reservada para la campaña final.

### Enrutamiento experimental de Chrome (2C.2)

Mezclador permite consultar la salida configurada de Chrome de escritorio en Windows 11 x64 **26300.10248**. El proceso auxiliar comprueba la interfaz moderna y exige una sesión atribuida a un único proceso verificado. La salida observada de un flujo se muestra por separado de la preferencia de Consola y Multimedia.

En 2C.2 se exigía el argumento de validación. Desde la aprobación de 2C.3 también se permite la orden explícita en desarrollo ordinario con las restricciones de 9C. Comunicaciones queda fuera del cambio.

#### Procedimiento de validación física del setter (2C.2)

1. En Windows 11 x64 26300.10248, prepara Chrome de escritorio con una única identidad de audio compatible y dos salidas activas. Anota las preferencias originales de los tres roles, la salida general, la salida de Wallpaper Engine y sus niveles. El procedimiento inicial parte de Consola y Multimedia en el mismo estado, preferiblemente **Predeterminado**. Pausa la reproducción antes de cambiar de destino y usa niveles bajos al verificar el resultado.
2. Ejecuta los comandos de **Desarrollo** y abre esta sesión de prueba sólo cuando el propietario autorice la escritura física.

   ```powershell
   dotnet run --project AudioControl.App/AudioControl.App.csproj -c Release --no-build --no-restore -- --validate-routing
   ```

3. En Mezclador, consulta Chrome, confirma la línea base, elige la otra salida y pulsa **Aplicar prueba**. Comprueba los resultados de Consola y Multimedia con el diagnóstico de solo lectura y en Configuración. Reanuda el audio a nivel bajo y verifica el endpoint activo. Si continúa en la salida anterior, recrea el flujo o vuelve a abrir Chrome manualmente. Comprueba que Comunicaciones, la salida general, el volumen, el silencio y Wallpaper Engine conservan su estado.
4. Consulta otra vez. Restaura la elección original mediante **Predeterminado** o el dispositivo que anotaste. Verifica los tres roles y que, al elegir **Predeterminado**, Chrome vuelva a seguir la salida general. Si la escritura resulta parcial, falla o supera el plazo, consulta qué se aplicó y recupera la selección individual desde **Configuración > Sistema > Sonido > Mezclador de volumen**. Cierra la ejecución de prueba y usa el arranque normal.

El propietario confirmó las **15 comprobaciones físicas de 2C.2** en Windows 11 x64 26300.10248. Validó el setter privado, el cambio de Chrome y la restauración a Predeterminado, Console y Multimedia, la conservación de Communications, volumen y silencio, y la independencia de las demás aplicaciones. También confirmó la protección de aplicaciones incompatibles, la alternativa oficial, el cierre del auxiliar y el reinicio sin escrituras involuntarias.

#### Resultados de 2C.2

Restauración bloqueada y Release correctos, con 166 pruebas superadas y sin fallos ni omisiones. En Windows 11 x64 26300.10248, tras 12 segundos de estabilización y durante 10 segundos de medición, Inicio registró **150,2 MiB residentes, 114,8 MiB privados y 0 ms de CPU**. Mezclador, con señal preexistente antes y después de la muestra, registró **183,0 MiB residentes, 144,6 MiB privados y 78,1 ms de CPU**. Una muestra anterior de 2C.2 registró 149,0 / 116,0 MiB y 0 ms en Inicio y 174,2 / 134,5 MiB y 46,9 ms en Mezclador. Son muestras puntuales. Los cierres de Inicio y Mezclador terminaron normalmente y no dejaron procesos auxiliares activos. La muestra de Mezclador sin señal se deja pendiente.

### Persistencia y compatibilidad (2C.3)

El propietario confirmó las 20 comprobaciones físicas de 2C.3 y la auditoría externa de NuGet sin vulnerabilidades detectadas en los seis proyectos. El arranque ordinario de desarrollo permite el enrutamiento experimental de Chrome de escritorio en Windows 11 x64 26300.10248 tras consultar la salida y pulsar Aplicar prueba. Para comprobar esta habilitación, repite el procedimiento físico de Chrome sin argumento de validación y confirma que reiniciar AudioControl no modifica la política. Comprueba también el interruptor local y una aplicación incompatible. `--validate-routing` conserva la prueba explícita para Chrome de escritorio en Windows 11 x64 26300.10248. El auxiliar permite consultar otros procesos Win32 atribuibles en esa revisión y muestra que la escritura para esos productos sigue sin validar. La [matriz de compatibilidad](docs/AUDIO_ROUTING_RESEARCH.md#consolidación-y-matriz-de-2c3) distingue lecturas, escrituras verificadas y pruebas futuras.

Para desactivar localmente el enrutamiento privado, inicia con el argumento siguiente. La variable local `AUDIOCONTROL_DISABLE_ROUTING=1` tiene el mismo efecto y prevalece sobre el modo de validación. **Abrir mezclador de Windows** sigue disponible.

```powershell
dotnet run --project AudioControl.App/AudioControl.App.csproj -c Release --no-build --no-restore -- --disable-routing
```

Mezclador separa la preferencia del último sondeo, la disponibilidad del dispositivo y la salida activa observada. Las notificaciones de Windows actualizan el estado del destino y la lista de salidas activas. Usa **Consultar salida** tras cambiar la preferencia desde Windows. AudioControl consulta el estado de Windows y no guarda reglas para aplicarlas al arrancar.

#### Validación física de 2C.3

1. Con Chrome de escritorio, dos salidas y la compilación validada, anota Console, Multimedia, Communications, la salida general, volumen y silencio. Comprueba en modo ordinario que consultar y reiniciar AudioControl no escriben. Repite con `--disable-routing` y verifica la alternativa de Windows.
2. En modo `--validate-routing`, consulta Chrome y establece explícitamente un destino. Contrasta los dos roles desde Windows o RoutingProbe y comprueba el sonido efectivo a nivel bajo. Cierra AudioControl y vuelve a abrirlo. Después cierra completamente Chrome y ábrelo con otro PID. Reinicia Windows. En cada paso vuelve a consultar y comprueba si persiste la asignación **hecha desde AudioControl**.
3. Cambia la salida general con la asignación explícita aún presente. Desconecta y reconecta el destino asignado. Si la prueba de hardware lo permite, deshabilítalo y habilítalo desde Windows. Comprueba el estado mostrado y la salida alternativa, y verifica que la asignación no se borra al desaparecer el dispositivo.
4. Mientras está visible una lectura previa de Chrome, cambia su preferencia desde Configuración. Una solicitud basada en el estado antiguo debe indicar el cambio externo. Confirma la preferencia con una consulta nueva. Restaura explícitamente **Predeterminado** y comprueba que Chrome sigue la salida general y que Communications y Wallpaper Engine conservan su estado.
5. Para Steam, Discord, VLC, Firefox, Edge, Wallpaper Engine y otros Win32 usa las condiciones de la matriz. Realiza consulta, observación y restablecimiento de cualquier preferencia que hayas cambiado desde Windows. Conserva las escrituras privadas excluidas para productos y aplicaciones empaquetadas no validados. Si el auxiliar falla o excede el plazo, consulta qué se aplicó y recupera la preferencia desde el mezclador de Windows.

#### Resultados de 2C.3

Restauración bloqueada y compilación Release correctas, con 0 advertencias y 0 errores. Pasaron 176 pruebas en la consolidación y 177 en el cierre con la regresión del modo ordinario, sin fallos ni omisiones. La nueva consulta de vulnerabilidades de NuGet no pudo completarse porque el entorno denegó el socket a `api.nuget.org:443`. Se mantiene el resultado histórico de la auditoría externa del propietario.

| Medición | RAM residente | Memoria privada | CPU |
| --- | ---: | ---: | ---: |
| Inicio, 10 s tras 12 s de estabilización | 168,78 MiB | 131,58 MiB | 0 ms |
| Mezclador con señal preexistente, mismo intervalo | 199,21 MiB | 155,66 MiB | 140,6 ms |
| Auxiliar durante una consulta de 2,394 s | 52,29 MiB | 15,23 MiB | 281,2 ms observados |
| App y auxiliar durante esa consulta | 258,34 MiB | 175,90 MiB | — |

Los valores de la consulta son picos muestreados. La suma de conjuntos residentes puede contar páginas compartidas dos veces. Antes de la aprobación física, una consulta Win32 desde Mezclador confirmó la lectura con la escritura ordinaria deshabilitada. El escenario real sin señal quedó pendiente porque se observó señal preexistente y se dejó intacta la reproducción.

La observación de 30 minutos terminó en **209,0 / 167,6 MiB** residentes y privados en 2C.2 y en **210,05 / 166,22 MiB** en 2C.3. La ejecución de 2C.3 incluyó 11 consultas de solo lectura y acabó con cero auxiliares. Hubo crecimiento inicial en ambas versiones y, durante los últimos 10 minutos, la memoria privada de 2C.3 pasó de 171,06 a 166,22 MiB. Los manejadores variaron de 713 al inicio a 724 al final, con 17 hilos al cierre de la muestra frente a 25 al inicio. No se observó crecimiento sostenido al final de las muestras. El muestreo no permite certificar la ausencia de fugas COM.

En cuatro muestras breves de Mezclador con señal, la memoria privada osciló entre 125,23 y 146,19 MiB en modo normal y entre 124,26 y 129,71 MiB con la desactivación local. El control de 10 minutos con enrutamiento desactivado terminó en 206,60 / 167,01 MiB. Estos resultados no aíslan una causa única del incremento histórico. El selector crea su lista de destinos cuando una consulta confirma la capacidad de escritura experimental.

El ensayo de 2.000 cambios y restauraciones simulados registró 76,80 → 80,95 MiB residentes, 34,97 → 39,11 MiB privados, 15,6 ms de CPU y 375 manejadores antes y después en el proceso de pruebas. Se verificó la liberación de cada adaptador simulado.

## Duplicación y sincronización experimentales (9A y 9B)

**Duplicación** copia la mezcla completa de una salida activa a hasta cuatro salidas secundarias mediante una única captura compartida. El original conserva su ruta. Añade o retira destinos con el motor detenido. Durante la reproducción puedes detener una copia desde su fila. La cola administrada admite 200 ms más el retardo elegido. Un fallo individual deja activas las demás copias. Se admiten PCM entero e IEEE Float mono o estéreo a 44,1 o 48 kHz. El máximo configurado limita los valores iniciales del 10 % por copia y del 100 % general.

Los deslizadores y botones de silencio ajustan las copias antes del inicio y en directo. Cada copia recibe el producto de los niveles general e individual. Cualquiera de los silencios deja su ganancia objetivo a cero. **Restaurar niveles seguros** repone esos valores dentro del límite y conserva los silencios activos. Los ajustes viven en memoria y el original, los endpoints y las sesiones conservan sus propios niveles.

En la compilación de desarrollo con validación explícita, **Básico** permite elegir el origen, añadir destinos y controlar las copias. **Profesional** añade el perfil (Baja latencia, Equilibrado o Estable), la compensación de deriva y un retardo de 0 a 150 ms por destino. Detén la sesión antes de ajustarlos. Añade retardo a la salida que oigas antes. Los ajustes iniciales son Equilibrado, compensación activa y 0 ms. En los tres formatos de ventana hay una parada general visible mientras se duplica audio.

**Desarrollador** muestra los formatos, relojes, cola, corrección y discontinuidades. Los cuadros faltantes se cuentan después del prellenado. La cola digital estimada excluye el trayecto acústico. La calibración acústica automática queda pendiente de una referencia de señal. [Modelo y validación de sincronización](docs/AUDIO_SYNCHRONIZATION.md)

Elige **Dispositivo completo** para la mezcla del endpoint o **Aplicación individual** para el PID seleccionado y su árbol de procesos. El selector muestra los motivos de incompatibilidad. Selecciona destinos distintos de los que ya usa el original y mantén niveles bajos. En desarrollo, el arranque ordinario permite preparar la selección en Profesional o Desarrollador con la captura deshabilitada. La distribución pública excluye estos controles. [Duplicación por aplicación](docs/APPLICATION_AUDIO_DUPLICATION.md) El siguiente comando se reserva para la validación física posterior del propietario. El motor permanece detenido hasta pulsar **Iniciar duplicación**.

```powershell
dotnet run --project AudioControl.App/AudioControl.App.csproj -c Release --no-build --no-restore -- --validate-duplication
```

Si falla una salida, las copias sanas siguen funcionando y cada fila muestra su estado. Si falla el origen, se detienen todas. Tras desconectar, suspender o perder el proceso seleccionado, revisa el origen, los destinos y los niveles antes de volver a iniciar. Un controlador bloqueado puede prolongar la liberación y mantener el botón de inicio deshabilitado. Los detalles de Desarrollador muestran la operación y el código disponibles. [Estabilidad y recuperación](docs/AUDIO_RESILIENCE.md)

3E pasó 306 pruebas con PCM sintético y el propietario confirmó la auditoría externa de NuGet de los seis proyectos sin vulnerabilidades detectadas. 3F pasó 326 pruebas, incluidas las de resistencia con 100 ciclos por combinación de origen y número de destinos. La verificación de cierre contrastó los seis proyectos con la caché oficial de NuGet y no detectó coincidencias con los avisos disponibles. El propietario comunicó 269 comprobaciones físicas positivas en 3G. El cierre automatizado de 9A y 9B pasó 467 pruebas. [Resultados y límites de la simulación](docs/AUDIO_RESILIENCE.md#verificación-conjunta-9a-y-9b) El cierre es provisional y la aceptación definitiva del bloque y el lanzamiento comercial siguen sujetos a los requisitos pendientes de sincronización, recuperación, rendimiento y estabilidad prolongada. [Registro del cierre provisional de 3G](docs/BLOCK_3_VALIDATION.md#registro-del-cierre-provisional-de-3g)

## Paquete local para Windows 11 x64

Desde la raíz, ejecuta `./scripts/empaquetar.ps1`. Requiere el SDK fijado en `global.json` y acceso a los paquetes bloqueados o a una caché que los incluya. La versión de la aplicación y del runtime se definen en `Directory.Build.props`. El script genera en `artifacts/distribution` un ZIP autónomo sin firmar y su SHA-256. La reproducción usa Windows PowerShell, el mismo SDK, las versiones fijadas y el contenido de la entrega. `./scripts/empaquetar.ps1 -Candidata rc.6B -ProbarInstalacion` comprueba instalación, actualización, recuperación, rechazo de archivos ajenos y desinstalación en un directorio temporal.

Extrae todo el ZIP y abre `app/AudioControl.App.exe`, o ejecuta `./Instalar.ps1 -Instalar` desde la carpeta extraída. El instalador conserva la ruta de ejecución bajo `%LOCALAPPDATA%\Programs\AudioControl`, deja una copia de la versión anterior y mantiene fuera de esa ruta las preferencias y los perfiles. Si usas el modo portable con inicio automático, desactiva el inicio antes de mover la aplicación y vuelve a activarlo desde la ruta nueva. Para desinstalar, desactiva el inicio, cierra desde la bandeja y retira únicamente la instalación y las copias identificadas. Consulta `LEEME.txt` para recuperar una copia.

Para generar el ZIP de validación añade `-ValidacionExperimental` al mismo comando. Su instalación predeterminada queda en `%LOCALAPPDATA%\Programs\AudioControl.Validation\AudioControl`.

La edición convencional deshabilita la duplicación, el micrófono experimental y el enrutamiento experimental por aplicación. El paquete omite el auxiliar RoutingProbe y las herramientas de pruebas. Sigue pendiente la validación en equipos limpios y la firma de distribución. La opción `-Candidata rc.6B` etiqueta el ZIP y los metadatos de producto y comprueba el bloqueo de los argumentos experimentales. [Campaña final unificada](docs/RELEASE_VALIDATION.md) [Publicación autónoma de .NET](https://learn.microsoft.com/en-us/dotnet/core/deploying/)

## Perfiles y escritorio

En **Perfiles**, guarda los niveles y silencios de los dispositivos activos, o actualiza un perfil con el estado actual. **Opciones avanzadas** permite incluir los roles predeterminados y asignar un atajo global, como `Ctrl+Alt+1`. Usa un campo de atajo vacío para quitarlo. Al aplicar un perfil se resumen los dispositivos completados, ausentes y con errores. Los perfiles se guardan en las preferencias locales y se aplican solo mediante una acción explícita. Los perfiles y atajos nunca inician capturas ni duplicación. Los ajustes opcionales de micrófono se cargan por separado.

**Ocultar en bandeja** mantiene disponibles los atajos. El menú de bandeja permite mostrar la ventana, aplicar un perfil o salir. **Preferencias** permite activar el inicio por usuario de Windows, desactivado por defecto. La activación registra el ejecutable sin argumentos en la clave Run del usuario. [Bandeja de Windows](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shell_notifyiconw) · [Atajos globales](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) · [Inicio por usuario](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys)

## Micrófono experimental · 9D

En desarrollo, el argumento `--validate-microphone` permite iniciar la captura manual. Selecciona una entrada y pulsa **Iniciar captura**. El arranque, la reconexión y los perfiles nunca abren el micrófono. La distribución pública mantiene la función deshabilitada.

- **Básico** permite iniciar, detener y restablecer efectos durante la validación. Compara los medidores **Entrada original** y **Salida procesada interna**. En Ultracompacto también puedes detener la captura.
- **Profesional** añade el filtro paso alto, la reducción de ruido estacionario, la detección de actividad, la puerta, las ganancias, el compresor y el limitador. Todos empiezan desactivados. Con efectos hay un techo base por muestra de −0,1 dBFS. **Restablecer efectos** recupera el paso directo.
- **Desarrollador** muestra formato, niveles digitales, tiempos de cálculo, contadores y ganancias. La capacidad del búfer y el coste de procesamiento no miden latencia acústica.

Durante la validación, en **Perfiles** selecciona un perfil existente y usa **Guardar efectos en el perfil**, **Cargar efectos** o **Quitar efectos del perfil**. Estas acciones solo gestionan parámetros locales. Aplicar los dispositivos de un perfil, incluso por atajo, deja intacta la cadena de procesamiento. Si pierdes la entrada o cambia el formato, espera a que se liberen los recursos y reinicia manualmente.

La monitorización es visual, sin escucha, grabación, transmisión ni salida virtual para otras aplicaciones. La reducción de ruido usa DSP convencional. La cancelación de eco sigue en simulación. [Procesamiento y resultados](docs/MICROPHONE_PROCESSING.md) · [Protocolo físico pendiente](docs/MICROPHONE_CAPTURE.md#validación-física-conjunta-4a4d)

## Micrófono virtual · 9E

**Viabilidad B.** Un cable virtual externo ya instalado y autorizado puede aportar la entrada de Windows. AudioControl aún no envía voz a otras aplicaciones. Sin compatibilidad validada con Discord, OBS, juegos ni clientes de comunicación. El ZIP público excluye el auxiliar experimental y los controladores.

En desarrollo, `dotnet run --project AudioControl.RoutingProbe -c Release --no-build --no-restore -- --inspect-virtual-microphone` consulta metadatos sin activar audio. El ensayo sintético sigue reservado a la campaña final. [Investigación, límites y protocolo](docs/VIRTUAL_MICROPHONE_RESEARCH.md)

Para generar el ZIP de comprobación sin sustituir el paquete general, usa `.\scripts\empaquetar.ps1 -Bloque 9e -ProbarInstalacion`. La etiqueta identifica la entrega local y conserva la versión del producto.

## Aislamiento de voz experimental · 9F

En desarrollo con `--validate-microphone`, activa **Aislamiento de voz experimental** en Básico. Durante una captura manual también puedes cambiarlo en Ultracompacto. En Profesional, ajusta la intensidad del 10 al 100 % (80 % inicial). Si se pierden consonantes o voces suaves, baja la intensidad o selecciona **Reducción de ruido estacionario**. Cada opción sustituye a la otra. Guardar o cargar efectos en un perfil conserva la elección sin abrir el micrófono.

El filtro local de CPU atenúa el fondo y protege componentes armónicos. No separa interlocutores. Desarrollador muestra periodicidad y atenuación instantánea de la banda media. La salida solo se mide dentro de la aplicación. La edición pública mantiene bloqueado el micrófono experimental. [Comparación, límites y pruebas](docs/VOICE_ISOLATION_RESEARCH.md)

Para reproducir el paquete de comprobación, ejecuta `.\scripts\empaquetar.ps1 -Bloque 9f -ProbarInstalacion`. Para verificar el parche sin preparar el índice, usa `.\scripts\entrega.ps1 -HeadEsperado 6ffc026 -Parche artifacts/phase-9f.patch`.

## Documentación

- [Arquitectura](docs/ARCHITECTURE.md)
- [Hoja de ruta](docs/ROADMAP.md)
- [Decisiones](docs/DECISIONS.md)
- [Dependencias](docs/DEPENDENCIES.md)
- [Seguridad](docs/SECURITY.md)
- [Historial](docs/CHANGELOG.md)
- [Investigación de salida por aplicación](docs/AUDIO_ROUTING_RESEARCH.md)
- [Investigación preparatoria de duplicación de audio](docs/AUDIO_DUPLICATION_RESEARCH.md)
- [Motor de duplicación experimental](docs/AUDIO_DUPLICATION_ENGINE.md)
- [Sincronización, deriva y latencia](docs/AUDIO_SYNCHRONIZATION.md)
- [Duplicación por aplicación](docs/APPLICATION_AUDIO_DUPLICATION.md)
- [Estabilidad y recuperación de la duplicación](docs/AUDIO_RESILIENCE.md)
- [Validación física del bloque 3](docs/BLOCK_3_VALIDATION.md)
- [Investigación de micrófono](docs/MICROPHONE_RESEARCH.md)
- [Motor de captura de micrófono](docs/MICROPHONE_CAPTURE.md)
