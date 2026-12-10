# AudioControl

Aplicación de escritorio propietaria para Windows 11 x64. En la fase 1B, **Inicio** destaca la salida multimedia predeterminada y permite ajustar el volumen y el silencio de las entradas y salidas activas compatibles. Los dispositivos inactivos están en secciones desplegables. La información emergente de cada dispositivo muestra su identificador de Windows.

Usa **Tab** para enfocar los controles. En un deslizador, las flechas cambian el volumen en un punto y **Re Pág**/**Av Pág** en cinco. Activa los botones de silencio con **Espacio**. El volumen se aplica tras una breve pausa. La lista refleja las notificaciones de Windows y **Actualizar** vuelve a consultar los dispositivos.

## Desarrollo

Requisitos: Windows 11 x64, SDK de .NET 10 y runtime de escritorio de .NET 10 x64. La CLI de .NET es suficiente. La primera restauración requiere acceso a NuGet o una caché con todos los paquetes.

```powershell
dotnet restore AudioControl.slnx --locked-mode --packages ./artifacts/nuget
dotnet build AudioControl.slnx -c Release --no-restore
dotnet test AudioControl.slnx -c Release --no-build --no-restore
dotnet run --project AudioControl.App/AudioControl.App.csproj -c Release --no-build --no-restore
```

En **Preferencias** puedes cambiar el idioma (español o inglés) y el tema (claro u oscuro). El cambio se guarda en `%LOCALAPPDATA%\AudioControl\preferences.json`. Los errores se registran en `%LOCALAPPDATA%\AudioControl\logs`. Si las preferencias faltan o no se pueden leer, se usa español y tema claro.

## Verificación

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

### Resultados de la fase 1B

- Restauración bloqueada y compilación Release correctas. 46 pruebas automatizadas superadas.
- La prueba de arranque en Windows comprobó la salida multimedia destacada, los controles de salida y de micrófono, la navegación y el cierre. Los controles de audio no se accionaron.
- En una prueba separada, el monitor enumeró 101 endpoints y emitió cero instantáneas espontáneas durante 10 segundos en reposo.
- En el mismo equipo, tras 12 segundos de estabilización y con la ventana de Inicio abierta, la muestra de 10 segundos registró 151,5 MiB residentes, 121,4 MiB privados y 0 ms de CPU medidos en 1A. En 1B registró 131,2 MiB residentes, 103,8 MiB privados y 0 ms de CPU medidos. Los valores corresponden a esa muestra.

## Documentación

- [Arquitectura](docs/ARCHITECTURE.md)
- [Hoja de ruta](docs/ROADMAP.md)
- [Decisiones](docs/DECISIONS.md)
- [Dependencias](docs/DEPENDENCIES.md)
- [Seguridad](docs/SECURITY.md)
- [Historial](docs/CHANGELOG.md)
