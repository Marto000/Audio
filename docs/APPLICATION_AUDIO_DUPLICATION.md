# Duplicación experimental por aplicación (3E)

**Aplicación individual** usa Process Loopback de Windows para capturar los flujos renderizados por el PID seleccionado y su árbol de procesos. La salida original conserva su enrutamiento y sus niveles. El mismo motor reparte la copia a un máximo de cuatro salidas. Se conserva **Dispositivo completo** como opción de origen explícita y ambas opciones comparten el mutex. La restauración bloqueada y Release finalizaron con cero errores y advertencias, y pasaron las 306 pruebas. El propietario confirmó la auditoría externa de NuGet de 3E sin vulnerabilidades directas ni transitivas detectadas en los seis proyectos. Las pruebas de ABI y simulación respaldan el diseño. El aislamiento acústico y la compatibilidad con aplicaciones concretas se comprobarán en 3G.

## Contratos públicos y compatibilidad

| Elemento | Uso en 3E |
| --- | --- |
| `ActivateAudioInterfaceAsync` | Llamada Win32 de `Mmdevapi.dll` con ruta UTF-16, IID de `IAudioClient`, parámetros, callback COM y puntero de operación. La ruta virtual es `VAD\Process_Loopback` (`VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK`). [Contrato de activación](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-activateaudiointerfaceasync) |
| `AUDIOCLIENT_ACTIVATION_PARAMS` | Tipo de activación 1. Los 12 bytes contienen un entero de 32 bits seguido de `AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS`, de 8 bytes, con PID de 32 bits y modo de 32 bits. Se comprueban tamaño y offsets 0, 4 y 8. [Estructuras del SDK público](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/um/audioclientactivationparams.h) |
| `PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE` | Valor 0 para incluir el PID y sus descendientes. El valor 1 de exclusión captura el audio ajeno al árbol y queda fuera del modo individual. [Enumeración de modos](https://learn.microsoft.com/windows/win32/api/audioclientactivationparams/ne-audioclientactivationparams-process_loopback_mode) |
| `PROPVARIANT` | `VT_BLOB = 65`, con variante x64 de 24 bytes, etiqueta a offset 0, tamaño a 8 y puntero alineado a 16. Los dos bloques viven hasta que la llamada de entrada ha vuelto y se ha recibido la finalización. [Ejemplo oficial de activación](https://github.com/microsoft/Windows-classic-samples/blob/main/Samples/ApplicationLoopback/cpp/LoopbackCapture.cpp) |
| `IActivateAudioInterfaceCompletionHandler` | Callback ágil entregado en MTA. `GetActivateResult` permite comprobar tanto el HRESULT de consulta como el resultado de la activación. Se contrastaron los IID y firmas con el SDK y se verificó el `QueryInterface` del callback local. [Cabecera MMDevice](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/um/mmdeviceapi.h) · [GetActivateResult](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-iactivateaudiointerfaceasyncoperation-getactivateresult) |

El ejemplo oficial y las estructuras indican un mínimo de compilación **20348**. La página de la función menciona **20438** para esos parámetros. AudioControl requiere **Windows 11 x64, compilación 22000 o posterior**, y la activación sigue sujeta al sistema. La matriz física de aplicaciones, controladores y equipos queda pendiente. [Ejemplo y requisitos](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [Parámetros de activación](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-activateaudiointerfaceasync#parameters)

El adaptador solicita un flujo compartido **PCM de 16 bits, estéreo, 44,1 kHz**, con loopback, notificación por evento y conversión PCM de Windows, como en la inicialización de referencia. El descriptor `WAVEFORMATEX` tiene 18 bytes y la extensión vacía. AudioControl registra el evento y el trabajador común drena paquetes por sondeo. Si el sistema rechaza el formato, la sesión termina con error. El lector conserva las banderas de silencio, discontinuidad y error de marca temporal. [Ejemplo oficial](https://github.com/microsoft/Windows-classic-samples/blob/main/Samples/ApplicationLoopback/cpp/LoopbackCapture.cpp) · [GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer)

## Identidad, árbol y realimentación

El selector reutiliza el inventario del Mezclador. Cada opción representa un PID observado, con su nombre, icono, estado de sesión y elegibilidad. Se requiere una sesión atribuida con identificador de instancia, PID, hora de creación y clave de ejecutable local. El adaptador conserva un manejador de consulta y espera. Revalida el proceso, la sesión y la ruta antes y después de activar y justo antes de iniciar el flujo. Una sesión inactiva es válida. Si sus flujos desaparecen después del inicio y el proceso sigue vivo, el motor permanece disponible para el silencio o la ausencia temporal de paquetes. [Identidad de sesión](https://learn.microsoft.com/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessioncontrol2-getsessioninstanceidentifier) · [Creación de procesos](https://learn.microsoft.com/windows/win32/api/processthreadsapi/nf-processthreadsapi-getprocesstimes)

Se excluyen procesos inaccesibles, de sistema, con sesiones ambiguas, y aplicaciones empaquetadas o con AUMID explícito. Se verifica de nuevo la identidad de paquete y AUMID por manejador nativo. Una opción puede aparecer con su motivo de incompatibilidad. Para aplicaciones con varios procesos, el modo incluye el árbol del **PID mostrado**. Procesos hermanos o padres fuera de ese árbol pueden quedar fuera. Varias pestañas pueden compartir el proceso de audio del navegador. La prueba física debe verificar la asignación real de flujos de cada aplicación. [Identidad de paquete](https://learn.microsoft.com/windows/win32/api/appmodel/nf-appmodel-getpackagefamilyname) · [AUMID](https://learn.microsoft.com/windows/win32/api/appmodel/nf-appmodel-getapplicationusermodelid) · [Alcance del ejemplo oficial](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)

Se bloquea AudioControl y sus ejecutables auxiliares como raíces. Para proteger el render del motor se exige que la raíz esté fuera de la ascendencia de AudioControl, contrastando las horas de creación y rechazando parentescos inciertos. Se bloquean destinos que ya tengan una sesión conocida del árbol. La comprobación de rutas se repite al inicio y aproximadamente cada segundo durante la copia. La instantánea Toolhelp puede mostrar parentescos obsoletos, el inventario puede ser parcial y el enrutamiento externo puede cambiar. La interfaz recuerda el alcance y la necesidad de comprobar las salidas originales. Los dispositivos virtuales y las rutas externas requieren especial atención. [PROCESSENTRY32W](https://learn.microsoft.com/windows/win32/api/tlhelp32/ns-tlhelp32-processentry32w)

## Activación, liberación y sincronización

El trabajador de captura MTA espera la finalización durante un máximo de cinco segundos, con cancelación. Si la espera se cancela o vence, se descarta cualquier cliente tardío y se retienen los parámetros y la operación hasta la notificación de Windows. La API pública carece de cancelación nativa, por lo que el adaptador evita acumular solicitudes pendientes. El plazo se aplica a la espera del callback. Una llamada síncrona de Windows o un controlador atascado todavía pueden retrasar la operación. El motor conserva la modalidad solicitada durante todo el ciclo. Ante fallo, cierre o pérdida de identidad del proceso detiene la copia y libera captura, renders, evento y manejador. [Activación y ciclo de vida](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-activateaudiointerfaceasync) · [Resultado asíncrono](https://learn.microsoft.com/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-iactivateaudiointerfaceasyncoperation-getactivateresult)

Las marcas de un paquete son posición de flujo y QPC en unidades de 100 ns. Se mantienen los filtros de confianza de 3D y el control por ocupación cuando el reloj no es fiable. La fuente virtual puede presentar una precisión y una latencia diferentes de las de un endpoint físico. Continúan los perfiles, el retardo manual, las rampas de 10 ms y el aislamiento de fallos de los destinos. El techo PCM de ambos modos sigue en **2.457.600 bytes** para el peor caso, además de objetos, manejadores y búferes del sistema. [GetBuffer](https://learn.microsoft.com/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer) · [Sincronización y memoria](AUDIO_SYNCHRONIZATION.md)

## Privacidad y validación física

El PCM, los candidatos, PIDs e identificadores de sesión permanecen en memoria. Se conserva `--validate-duplication`, el inicio manual y el 10 % por copia nueva. Los flujos protegidos quedan sujetos a Windows y pueden producir silencio o un error. El fallo de un origen conserva el error de esa modalidad. Las pruebas automatizadas simulan la selección, la activación y la distribución. Las comprobaciones físicas de aislamiento se agrupan en [3G](BLOCK_3_VALIDATION.md#pendientes-de-3e-para-3g). [Restricciones de loopback](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording)

## Rendimiento simulado

Se midió un proceso de pruebas separado por caso, con 20 ciclos de inicio y parada, 12 s de estabilización y 10 s de muestreo. 3D usó origen por endpoint simulado. 3E usó PCM sintético de 44,1 kHz y un retraso artificial nominal de 12 ms en la activación. Las medidas incluyen el proceso de pruebas, su planificador y el adaptador simulado.

| Fase y destinos | RAM residente | Memoria privada | CPU | Hilos / manejadores | Cuadros en cola, mín. / media / máx. |
| --- | ---: | ---: | ---: | ---: | ---: |
| 3D · 1 | 88,37 MiB | 42,85 MiB | 203,12 ms | 22–23 / 392 | 1.930 / 2.065 / 2.179 |
| 3E · 1 | 91,04 MiB | 45,17 MiB | 78,12 ms | 23 / 392 | 2.109 / 2.310 / 2.345 |
| 3D · 4 | 88,61 MiB | 43,32 MiB | 78,12 ms | 25–26 / 407 | 7.924 / 8.224 / 8.590 |
| 3E · 4 | 91,38 MiB | 45,15 MiB | 109,38 ms | 26 / 408–409 | 8.461 / 8.891 / 9.256 |

En 3E hubo **0 descartes y 0 discontinuidades** en ambos casos. El contador de silencio, incluido el prellenado, registró **2.400** y **9.600 cuadros**. La demora media desde la solicitud hasta que se confirmó la primera salida fue de **16,91 ms** con una y **16,73 ms** con cuatro. La parada media tardó **0,25 y 0,15 ms** respectivamente. Se verificó la liberación de los adaptadores y la devolución del recurso de exclusión en todos los ciclos. El recuento tras recolección fue **374 / 383 / 383** y **374 / 383 / 385**, antes de los ciclos, después de los ciclos y al terminar. La diferencia de RAM residente del host fue inferior a 3 MiB. Son muestras puntuales y las cifras de activación, memoria y liberación no caracterizan los controladores ni los recursos WASAPI nativos.

```powershell
$env:AUDIOCONTROL_MEASURE_PROCESS_LOOPBACK_TEST = '1'
foreach ($count in @(1, 4)) {
    dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~ApplicationCaptureCyclesAndOptionalSyntheticPerformance&DisplayName~count: $count" --logger 'console;verbosity=detailed'
}
Remove-Item Env:AUDIOCONTROL_MEASURE_PROCESS_LOOPBACK_TEST
```

## Consolidación en 3F

Después de cancelar una activación, el motor retiene la exclusión hasta que se libera el cliente tardío si llega. El plazo permite mostrar la espera mientras sigue pendiente. Los fallos distinguen el servicio de audio, el acceso denegado y la pérdida de identidad. Las comprobaciones de rutas siguen a los destinos cuyos trabajadores aún no han terminado. Una sesión ausente o sin señal puede continuar en silencio mientras la identidad del proceso siga siendo válida. El aislamiento entre aplicaciones sigue pendiente de comprobación física. [Ciclo de vida y recuperación](AUDIO_RESILIENCE.md)
