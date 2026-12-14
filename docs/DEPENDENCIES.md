# Dependencias y licencias

## Consolidación rc.4 · 14 de diciembre de 2026

Se reutiliza A1. No cambian los paquetes, las versiones ni el runtime. El bloqueo autónomo del auxiliar de validación coincide con el de la aplicación, con las mismas referencias y hashes. Solo se incluye su transporte de rutas por IPC, con las restricciones de [9C](AUDIO_ROUTING_RESEARCH.md). Se excluyen las herramientas de prueba de micrófono virtual. La edición convencional no incluye el auxiliar.

## Revisión del 13 de diciembre de 2026 · 9G

Sin cambios de dependencias ni costes. El comando de auditoría directa y transitiva devolvió 3 al denegarse el socket a api.nuget.org. Como control adicional se extrajeron 15 pares únicos de paquete y versión de los diez archivos de bloqueo de seis proyectos. NuGet.Versioning del SDK contrastó cada versión con los intervalos de las páginas locales base y update. Cero coincidencias. Los identificadores de ambas páginas coinciden con el [índice de NuGet](https://api.nuget.org/v3/vulnerabilities/index.json) del 12 de diciembre a las 05:31:20 UTC. Es un cotejo de caché. En el bloque 10 el propietario confirmó que la auditoría externa de NuGet se completó en los seis proyectos sin vulnerabilidades detectadas en los orígenes consultados. Se registra por separado en [A1](RELEASE_VALIDATION.md). Las restauraciones bloqueadas de validación y empaquetado usaron caché y NuGetAudit=false solo en el proceso.

El SDK fijado es 10.0.402. El proceso de pruebas usa 10.0.13 y la candidata autónoma usa 10.0.16, versión de seguridad del 8 de diciembre según los [metadatos de .NET 10](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json). En A1 se contrastó el runtime con los metadatos de Microsoft. El SDK fijado para reproducir la compilación difiere del 10.0.405 publicado y no se distribuye con la candidata. Se contrastaron los tres paquetes de runtime, escritorio y host con los SHA-256 fijados, y los binarios críticos con los paquetes. La candidata incluye la licencia MIT de NAudio, las de .NET y los avisos de terceros. Solo se publican recursos satélite en español e inglés. La sonda y los bancos de pruebas son internos.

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

En 2C.1 se añade el ejecutable aislado `AudioControl.RoutingProbe`. El diagnóstico reutiliza Core, Audio e Infrastructure y el runtime de Windows. El lock de Tests añade esa referencia de proyecto y el ejecutable tiene su propio archivo de bloqueo. Se conservan los mismos paquetes y versiones. Los contratos privados se contrastaron documentalmente y sólo se incorporó el enlace de lectura propio, separado de App. Las referencias de licencia no comercial y GPLv3 se usaron como fuentes técnicas. [Fuentes, licencias y ABI](AUDIO_ROUTING_RESEARCH.md#fuentes-y-licencias)

El propietario completó externamente la auditoría de NuGet de 2C.1 con `dotnet list AudioControl.slnx package --vulnerable --include-transitive`. Ninguno de los seis proyectos presentó vulnerabilidades según los orígenes consultados, incluidas las dependencias transitivas.

En 2C.2 App incluye el ejecutable de RoutingProbe como auxiliar sin referenciar su ensamblado. Se reutilizan .NET, WinRT, Core Audio y Job Objects de Windows. Los cambios de bloqueo corresponden a referencias entre proyectos. El setter se declaró a partir de hechos de ABI contrastados, sin reutilizar código ni binarios de las referencias. [Contrato y fuentes](AUDIO_ROUTING_RESEARCH.md#contrato-de-escritura-contrastado-para-2c2)

2C.3 conserva los mismos paquetes y licencias. La investigación preparatoria de duplicación estudia APIs de Windows, los ejemplos MIT y opciones de remuestreo sin incorporar código ni binarios. La auditoría de vulnerabilidades de 2C.3 se intentó de nuevo y el sandbox denegó el socket a NuGet. El propietario confirmó externamente la auditoría de cierre sin vulnerabilidades detectadas en los seis proyectos. [Investigación de duplicación](AUDIO_DUPLICATION_RESEARCH.md)

3A reutiliza las enumeraciones de NAudio.Wasapi 2.2.1. El adaptador propio usa declaraciones de COM del SDK público para conservar íntegro `WAVEFORMATEXTENSIBLE` y controlar la liberación de cada referencia. La conversión PCM se implementa en C# con la biblioteca estándar. Se conservaron los paquetes y archivos de bloqueo. La auditoría ejecutada en el cierre de 3A con `dotnet list AudioControl.slnx package --vulnerable --include-transitive --no-restore` no informó vulnerabilidades directas ni transitivas en los seis proyectos según NuGet. [Motor y fuentes](AUDIO_DUPLICATION_ENGINE.md)

3B conserva las versiones y los archivos de bloqueo. Cada render usa los mismos contratos públicos de WASAPI y su propio trabajador administrado. La auditoría local se intentó y el entorno denegó el socket a `api.nuget.org:443`. El propietario completó después la auditoría externa de 3B y NuGet no informó vulnerabilidades en los seis proyectos. [Arquitectura de duplicación](AUDIO_DUPLICATION_ENGINE.md)

3C usa operaciones atómicas y aritmética PCM de la biblioteca estándar de .NET. Las dependencias y los archivos de bloqueo conservan las versiones de 3B. La auditoría ejecutada en 3C con `dotnet list AudioControl.slnx package --vulnerable --include-transitive --no-restore` no detectó vulnerabilidades directas ni transitivas en los seis proyectos.

3D añade el contrato público IAudioClock del SDK de Windows. La validación de relojes, el PI y el remuestreo usan código local y conservan los paquetes y sus archivos de bloqueo. La auditoría de 3D no informó vulnerabilidades directas ni transitivas en los seis proyectos. [Contratos y fuentes](AUDIO_SYNCHRONIZATION.md#fuentes-de-tiempo-y-contratos-públicos)

3E usa los contratos públicos de `Mmdevapi.dll` y de consulta de procesos de Windows. El ejemplo de Microsoft sirvió para contrastar la inicialización y sus estructuras. Se conservan las dependencias y los archivos de bloqueo. La auditoría de 3E se intentó y el entorno denegó el socket a `api.nuget.org:443`. El propietario completó la auditoría externa de 3E. NuGet no informó vulnerabilidades directas ni transitivas en los seis proyectos. [Fuentes públicas](APPLICATION_AUDIO_DUPLICATION.md#contratos-públicos-y-compatibilidad)

MIT y Apache-2.0 permiten el uso en software propietario. Conserva los textos de licencia y avisos aplicables en cualquier distribución. Los paquetes de prueba quedan en el proyecto Tests. xUnit v2 está deprecado en NuGet. Su sustitución puede evaluarse como mantenimiento del entorno de pruebas.

La primera restauración dentro del entorno restringido falló con NU1301 por el acceso de red a NuGet. La restauración autorizada completó la descarga con una caché local en `artifacts/nuget`. Los archivos `packages.lock.json` registran versiones y hashes.

[NAudio.Wasapi](https://www.nuget.org/packages/NAudio.Wasapi/2.2.1) · [Microsoft.NET.Test.Sdk](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.14.1) · [xUnit](https://www.nuget.org/packages/xunit/2.9.3) · [Licencia de xunit.abstractions](https://github.com/xunit/abstractions.xunit/blob/main/license.txt)

3F conserva paquetes, versiones, licencias y archivos de bloqueo. Usa las primitivas de tiempo, cancelación y canales de .NET y la notificación de energía ya disponible en Windows Desktop. Los cambios de WASAPI usan interfaces públicas existentes. La auditoría inicial de 3F con `dotnet list AudioControl.slnx package --vulnerable --include-transitive --no-restore` no informó vulnerabilidades directas ni transitivas en los seis proyectos. Al repetirla para el cierre sobre `7f4e906`, el entorno denegó el acceso a `api.nuget.org:443`. Se cotejaron las versiones restauradas, incluidas las transitivas, con las páginas oficiales de avisos base y de actualización conservadas en la caché local de NuGet. Se usaron los rangos de versión del SDK instalado. No hubo coincidencias en los seis proyectos con los avisos disponibles hasta el **10 de diciembre de 2026 a las 17:29 UTC**.

## Actualización de seguridad de la candidata

El propietario informó el 11/12/2026 de una auditoría NuGet favorable de seis proyectos, sin vulnerabilidades detectadas, en 3,6 segundos. Ese resultado no acredita por sí solo el runtime distribuido. La corrección fija .NET y Windows Desktop autónomos en 10.0.16. El SDK 10.0.402 selecciona 10.0.16 para ambos runtime packs y para el lanzador win-x64. Microsoft distribuye también el SDK 10.0.405 con este runtime. [Publicación de .NET 10.0.16](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.16/10.0.16.md)

Tras fijar 10.0.16, la auditoría directa y transitiva repitió el resultado favorable en los seis proyectos, con código 0 y 2,4 segundos. Los tres paquetes de rc.2 fueron verificados mediante sus firmas de Microsoft y NuGet, con código 0.

En este entorno, la restauración bloqueada de rc.2 terminó con NU1301 por la denegación del socket a NuGet. Posteriormente, el propietario completó la restauración bloqueada, verificó los tres paquetes y generó correctamente el ZIP rc.2, incluida la prueba automatizada de instalación y actualización. Los runtime packs se descargan mediante PackageDownload, fuera de las entradas ordinarias de los archivos de bloqueo. Para reanudar, restaurar desde NuGet en un entorno autorizado y actualizar packaging/runtime-hashes.json con la versión y los SHA-256 de los dos paquetes oficiales comprobados. El empaquetado valida esos hashes y coteja binarios distribuidos contra el contenido de los paquetes.

## Auditoría del candidato del bloque 7

La auditoría directa y transitiva conservó la configuración habitual. NuGet tenía solo nuget.org habilitado. El nombre resolvió a una dirección IPv4 y la conexión TCP a 443 fue denegada por los permisos del entorno. La petición HTTPS al índice falló antes de establecer conexión. El resultado queda no concluyente. La campaña final conserva la auditoría en un entorno con acceso al origen. [NU1900](https://learn.microsoft.com/en-us/nuget/reference/errors-and-warnings/nu1900)

## Redistribución local en el bloque 6

El ZIP incluye NAudio.Core y NAudio.Wasapi 2.2.1, los runtime packs oficiales de .NET y Windows Desktop fijados y los textos de licencia y avisos correspondientes en `licencias`. Los avisos agregados se copian del SDK fijado y complementan los que incluye el runtime. Los archivos de bloqueo públicos son independientes de los de desarrollo. [Licencia de NAudio](https://github.com/naudio/NAudio/blob/v2.2.1/license.txt) · [Avisos de WPF](https://github.com/dotnet/wpf/blob/v10.0.13/THIRD-PARTY-NOTICES.TXT)

## Micrófono en 4A

Se conservan los manifiestos y archivos de bloqueo. Se reutilizan WASAPI público, NAudio.Wasapi 2.2.1, NAudio.Core transitivo y las primitivas estándar de .NET. El comando de auditoría directa y transitiva terminó con código 0, pero `NU1900` indica que NuGet no pudo consultar `api.nuget.org:443`. La auditoría externa queda **no concluyente**. Las opciones de reducción de ruido, voz, eco y controladores se estudiaron sin incorporar paquetes, modelos ni binarios. [Investigación y licencias](MICROPHONE_RESEARCH.md)

4B–4D usan C# y la biblioteca estándar. Los paquetes, versiones y lockfiles se conservan. RNNoise y Silero son candidatos externos con comprobaciones de artefactos pendientes. La auditoría de la entrega conjunta sigue no concluyente por `NU1900`. [Candidatos y licencias](MICROPHONE_RESEARCH.md#artefactos-candidatos-para-etapas-posteriores)

## Apariencia del bloque 8

Se reutilizan WPF, Microsoft.Win32 y las bibliotecas de Windows 11 user32 y shcore sin paquetes adicionales. El modo automático consulta en solo lectura el valor del usuario `Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`. Es un detalle de implementación de Windows sin contrato estable. Si falta, cambia de tipo o no se permite su lectura, se usa el tema claro. Los dos temas manuales siguen disponibles. Tiene prioridad el alto contraste del sistema.

El diagnóstico consulta los contratos públicos WASAPI IAudioClient.GetMixFormat y GetDevicePeriod sin inicializar flujos. La bandeja carga el ICO A3.2 mediante LoadImageW y lo libera con DestroyIcon. Se consulta en solo lectura SystemUsesLightTheme en la misma clave de personalización. Este valor tampoco tiene contrato estable. Si no está disponible o se usa alto contraste, se toma como referencia la luminosidad del fondo de ventana del sistema. No se incorporan paquetes ni servicios externos.

## Auditoría de 9D · 12 de diciembre de 2026

Se ejecutó `scripts/auditar.ps1` para resolver el pendiente de 9C. Código 3 en 19,0 s por denegación del socket a `api.nuget.org:443`. Resultado en línea **no concluyente**. Como contraste, los 15 pares únicos de paquete y versión directos o transitivos de los diez archivos de bloqueo de los seis proyectos se cotejaron con las páginas base y actualización de la caché oficial de NuGet, usando NuGet.Versioning del SDK. Cero coincidencias con los avisos hasta 2026-12-11 05:33:20 UTC. Sin cambios de dependencias, licencias ni runtime. La restauración y el empaquetado usaron las cachés locales sin auditoría de red. A1 sigue pendiente en un entorno con acceso.

## 9E · Interoperabilidad opcional

El propietario comunicó la auditoría externa de NuGet de los seis proyectos sin vulnerabilidades detectadas para la base `5b622b4`. 9E conserva los archivos de bloqueo y el runtime. Se reutilizó ese resultado para la entrega local. A1 mantiene la revisión de la candidata final y su runtime.

Solo el auxiliar de desarrollo consulta Configuration Manager y SetupAPI para verificar los pares virtuales de Windows. Sin paquetes adicionales, SDK de terceros, controladores ni licencias nuevas. [Fuentes, condiciones comerciales y comprobaciones pendientes](VIRTUAL_MICROPHONE_RESEARCH.md).

## 9F · Aislamiento adaptativo

Implementación propia en C# con la biblioteca estándar de .NET 10. Cero dependencias directas o transitivas nuevas, pesos, binarios nativos o costes añadidos. Los proyectos, archivos de bloqueo y runtime público siguen como en `6ffc026`. Se reutiliza la evidencia de 9E para este conjunto. Restauración bloqueada y empaquetado con las cachés locales y `NuGetAudit=false` solo en los procesos de verificación. Sin auditoría en línea nueva. A1 permanece pendiente para la candidata.

[Evaluación de código, pesos, avisos y motores](VOICE_ISOLATION_RESEARCH.md). Ningún candidato externo se incluye o descarga.
