# Dependencias y licencias

| Uso | Paquetes resueltos | Licencia |
| --- | --- | --- |
| Aplicación | NAudio.Wasapi 2.2.1 y NAudio.Core 2.2.1 (transitiva) | MIT |
| Pruebas | Microsoft.NET.Test.Sdk 17.14.1; Microsoft.CodeCoverage, Microsoft.TestPlatform.ObjectModel y Microsoft.TestPlatform.TestHost 17.14.1 (transitivas) | MIT |
| Pruebas | Newtonsoft.Json 13.0.3 (transitiva) | MIT |
| Pruebas | xunit 2.9.3; xunit.core, xunit.assert, xunit.extensibility.core y xunit.extensibility.execution 2.9.3; xunit.analyzers 1.18.0; xunit.abstractions 2.0.3; xunit.runner.visualstudio 3.1.1 | Apache-2.0 |

El runtime de escritorio de .NET 10 proporciona WPF y la biblioteca estándar proporciona System.Text.Json. Windows proporciona Core Audio y WASAPI. NuGet resolvió los paquetes para .NET 10 y la solución se compiló con el SDK 10.0.402. Las ocho pruebas se ejecutaron con el runtime 10.0.13. La compatibilidad del código de audio con dispositivos reales queda para fases posteriores.

MIT y Apache-2.0 permiten el uso en software propietario. Conserva los textos de licencia y avisos aplicables en cualquier distribución. Los paquetes de prueba quedan en el proyecto Tests. xUnit v2 está deprecado en NuGet. Su sustitución puede evaluarse como mantenimiento del entorno de pruebas.

La primera restauración dentro del entorno restringido falló con NU1301 por el acceso de red a NuGet. La restauración autorizada completó la descarga con una caché local en `artifacts/nuget`. Los archivos `packages.lock.json` registran versiones y hashes.

[NAudio.Wasapi](https://www.nuget.org/packages/NAudio.Wasapi/2.2.1) · [Microsoft.NET.Test.Sdk](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.14.1) · [xUnit](https://www.nuget.org/packages/xunit/2.9.3) · [Licencia de xunit.abstractions](https://github.com/xunit/abstractions.xunit/blob/main/license.txt)
