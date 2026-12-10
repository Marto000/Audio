# AudioControl

Aplicación de escritorio propietaria para Windows 11 x64. La fase 0 ofrece una ventana WPF con navegación y preferencias locales de idioma y tema. Los controles de audio se incorporarán en fases posteriores.

## Desarrollo

Requisitos: Windows 11 x64, SDK de .NET 10 y runtime de escritorio de .NET 10 x64. La CLI de .NET es suficiente. La primera restauración requiere acceso a NuGet o una caché con todos los paquetes.

```powershell
dotnet restore AudioControl.slnx --locked-mode --packages ./artifacts/nuget
dotnet build AudioControl.slnx -c Release --no-restore
dotnet test AudioControl.slnx -c Release --no-build --no-restore
dotnet run --project AudioControl.App/AudioControl.App.csproj -c Release --no-build --no-restore
```

En **Preferencias** puedes cambiar el idioma (español o inglés) y el tema (claro u oscuro). El cambio se guarda en `%LOCALAPPDATA%\AudioControl\preferences.json`. Los errores se registran en `%LOCALAPPDATA%\AudioControl\logs`. Si las preferencias faltan o no se pueden leer, se usa español y tema claro.

## Documentación

- [Arquitectura](docs/ARCHITECTURE.md)
- [Hoja de ruta](docs/ROADMAP.md)
- [Decisiones](docs/DECISIONS.md)
- [Dependencias](docs/DEPENDENCIES.md)
- [Seguridad](docs/SECURITY.md)
- [Historial](docs/CHANGELOG.md)
