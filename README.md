# AudioControl

Aplicación de escritorio propietaria para Windows 11 x64. En la fase 1A, **Inicio** muestra las entradas y salidas que Windows expone, su estado, los roles predeterminados y, cuando están disponibles, el volumen y el silencio. Los endpoints inactivos se pueden desplegar por separado. El identificador de Windows está en la información emergente de cada dispositivo.

La lista se actualiza con las notificaciones de Windows. **Actualizar** vuelve a consultar el inventario. Si faltan datos o alguna suscripción no está disponible, la aplicación muestra el estado y vuelve a intentar la lectura. El volumen y el silencio son informativos.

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

Las pruebas de `dotnet test` usan un origen de dispositivos simulado. Para una comprobación de integración de solo lectura, abre Inicio en Windows, compara ambas listas con Configuración de sonido, comprueba los roles mostrados, despliega los dispositivos inactivos y pulsa Actualizar. Los cambios externos de volumen, silencio y roles, y la conexión y desconexión física, requieren una sesión de verificación con hardware y autorización para efectuar esos cambios.

## Documentación

- [Arquitectura](docs/ARCHITECTURE.md)
- [Hoja de ruta](docs/ROADMAP.md)
- [Decisiones](docs/DECISIONS.md)
- [Dependencias](docs/DEPENDENCIES.md)
- [Seguridad](docs/SECURITY.md)
- [Historial](docs/CHANGELOG.md)
