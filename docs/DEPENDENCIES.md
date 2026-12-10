# Dependencias y licencias

| Uso | Paquetes resueltos | Licencia |
| --- | --- | --- |
| Aplicación | NAudio.Wasapi 2.2.1 y NAudio.Core 2.2.1 (transitiva) | MIT |
| Pruebas | Microsoft.NET.Test.Sdk 17.14.1; Microsoft.CodeCoverage, Microsoft.TestPlatform.ObjectModel y Microsoft.TestPlatform.TestHost 17.14.1 (transitivas) | MIT |
| Pruebas | Newtonsoft.Json 13.0.3 (transitiva) | MIT |
| Pruebas | xunit 2.9.3; xunit.core, xunit.assert, xunit.extensibility.core y xunit.extensibility.execution 2.9.3; xunit.analyzers 1.18.0; xunit.abstractions 2.0.3; xunit.runner.visualstudio 3.1.1 | Apache-2.0 |

El runtime de escritorio de .NET 10 proporciona WPF y la biblioteca estándar proporciona System.Text.Json. Windows proporciona Core Audio y WASAPI. NuGet resolvió los paquetes para .NET 10 y la solución se compiló con el SDK 10.0.402. Las pruebas se ejecutaron con el runtime 10.0.13. La fase 1A mantiene las versiones y añade la referencia de Tests a Audio. El archivo de bloqueo de Tests refleja ese cambio. En la fase 1B, Tests incorpora una referencia a App y usa WPF del runtime de escritorio de .NET 10 para comprobar los enlaces reales con un controlador simulado. La versión de todos los paquetes NuGet permanece fija.

El adaptador reutiliza de NAudio 2.2.1 los tipos y claves de propiedades de Core Audio, el contrato de notificación de endpoints y el layout de PROPVARIANT. En esta versión, los wrappers de dispositivo, colección y propiedad no exponen liberación determinista de todos sus recursos. El adaptador usa directamente las interfaces publicadas del SDK donde necesita controlar la liberación de COM y la memoria nativa. [MMDevice de NAudio 2.2.1](https://github.com/naudio/NAudio/blob/v2.2.1/NAudio.Wasapi/CoreAudioApi/MMDevice.cs) · [MMDeviceCollection de NAudio 2.2.1](https://github.com/naudio/NAudio/blob/v2.2.1/NAudio.Wasapi/CoreAudioApi/MMDeviceCollection.cs) · [IMMDeviceEnumerator](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-immdeviceenumerator)

La fase 1C añade un adaptador propio para la interfaz privada IPolicyConfig que ya proporciona Windows. Para contrastar su ABI se consultaron declaraciones públicas de EarTrumpet, bajo MIT con exclusiones explícitas en su archivo de licencia, y SoundSwitch, bajo GPLv3. No se incorporaron sus binarios ni se reutilizó su código de implementación. La declaración local contiene el identificador de la clase e interfaz, las posiciones reservadas y la única firma necesaria. Las licencias de esos proyectos no forman parte del producto. [EarTrumpet](https://github.com/File-New-Project/EarTrumpet/blob/master/EarTrumpet/Interop/MMDeviceAPI/IPolicyConfig.cs) · [SoundSwitch](https://github.com/Belphemur/SoundSwitch/blob/dev/SoundSwitch.Audio.Manager/Interop/Interface/Policy/IPolicyConfig.cs) · [Licencia de EarTrumpet](https://github.com/File-New-Project/EarTrumpet/blob/master/LICENSE) · [Licencia de SoundSwitch](https://github.com/Belphemur/SoundSwitch/blob/dev/README.md#license-gplv3)

En 2A, Audio reutiliza las enumeraciones públicas de sesión de NAudio 2.2.1. Las declaraciones de Windows SDK de sólo lectura controlan directamente las referencias COM y el registro de callbacks. Infrastructure usa WPF del runtime de escritorio existente para transformar iconos locales en PNG de 16 × 16. Los proyectos mantienen las mismas versiones de NuGet. [Enumeración de sesiones](https://learn.microsoft.com/windows/win32/api/audiopolicy/nn-audiopolicy-iaudiosessionenumerator)

En 2B se amplía la declaración pública local de `ISimpleAudioVolume` con los setters del SDK y su GUID de contexto por referencia. Se conservan las enumeraciones de NAudio 2.2.1, las versiones de paquetes y los archivos de bloqueo. Las referencias externas estudiadas para 2C se usan como documentación técnica. [Contrato público ISimpleAudioVolume](https://learn.microsoft.com/windows/win32/api/audioclient/nn-audioclient-isimpleaudiovolume)

MIT y Apache-2.0 permiten el uso en software propietario. Conserva los textos de licencia y avisos aplicables en cualquier distribución. Los paquetes de prueba quedan en el proyecto Tests. xUnit v2 está deprecado en NuGet. Su sustitución puede evaluarse como mantenimiento del entorno de pruebas.

La primera restauración dentro del entorno restringido falló con NU1301 por el acceso de red a NuGet. La restauración autorizada completó la descarga con una caché local en `artifacts/nuget`. Los archivos `packages.lock.json` registran versiones y hashes.

[NAudio.Wasapi](https://www.nuget.org/packages/NAudio.Wasapi/2.2.1) · [Microsoft.NET.Test.Sdk](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.14.1) · [xUnit](https://www.nuget.org/packages/xunit/2.9.3) · [Licencia de xunit.abstractions](https://github.com/xunit/abstractions.xunit/blob/main/license.txt)
