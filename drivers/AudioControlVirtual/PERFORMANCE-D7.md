# RC8C-D7 · Estabilidad, rendimiento y fiabilidad

## Alcance e identidad

**CONDITIONAL para laboratorio sintético.** HEAD inicial real `3a4cfb932f9090084170a31d3215cb43a7d559ec`, con los 15 archivos D6 ya preparados en el índice y sin diferencias adicionales de trabajo. El árbol consolidado `8bbb772fab7760f8760d671843cbefe2d7d2ae47` coincide con la verificación D6. Regresión base 726/726 Release en 47 s. Se conservó ese índice y se desarrolló en `artifacts/rc8c-d7/work`. Se entregan el parche completo contra HEAD y el delta D7 contra el árbol D6 para evitar reaplicar sus cambios.

## Investigación de los 3.120 B

El fallo comunicado afectaba a `FullChainBudgetAndSyntheticEndurance`. La revisión de `MicrophoneSignal.Measure`, la cadena convencional y el aislamiento de voz encontró estado de tamaño fijo y operaciones sobre spans y arrays ya existentes. La configuración permanece estable durante el bucle y el DSP no usa trabajadores F12/F13 en este ensayo estéreo.

Se reprodujo la base con Release y la misma aserción exacta de 0 B en ambos modos. La opción `AUDIOCONTROL_D7_ALLOC_TRACE=1` registra, en una tabla de ocho entradas reservada antes de medir, índice de paquete y delta de asignaciones entre paquetes, antes de Measure, dentro de Measure y en el temporizador. Solo emite el diagnóstico al terminar. Mantiene el calentamiento D6 de 200 paquetes audibles, de modo que la primera transición a silencio sigue dentro de la medición. La opción de estrés existente pasa de 180.000 a 360.000 paquetes por modo, una hora virtual a 48 kHz y bloques de 10 ms.

- Base sin instrumentación, regresión completa 726/726. Base instrumentada, 12 procesos nuevos, 24 casos, 0 B y segunda regresión completa 726/726. Dos horas virtuales convencionales y de aislamiento, una por modo, también 0 B.
- D7 conserva la aserción de cero y las pruebas de pico, RMS, discontinuidad y descartes. Se descartó un cambio preliminar de copias de historial DSP que no ofreció una mejora reproducible. El procesamiento de voz conserva el código D6.
- El delta histórico de 3.120 B no se reprodujo. Sigue pendiente atribuir su origen exacto. Los resultados descartan una asignación repetible en los caminos medidos bajo estas condiciones. Si reaparece, conservar TRX con los ocho registros y el entorno de .NET antes de investigar el método señalado. No se suprime el fallo, se resta una cantidad fija ni se desactiva la compilación por niveles para hacer pasar la suite.

## Cambios D7

- Prellenado del transporte propietario con perfil Low de 25 ms frente a Balanced de 45 ms. Capacidad máxima, expiración y corrección de deriva conservadas. Al retroceder el reloj se purgan admisiones futuras. El consumidor despierta al completar el lote de captura, con espera auxiliar de 10 ms. Reutiliza el crédito positivo más reciente durante un máximo de 10 ms, comprobando consentimiento y plazos. Como solo el productor autorizado gasta créditos, la estimación es conservadora. Cada SUBMIT sigue validando estado vivo, generación, secuencia y vencimiento en kernel. Las consultas explícitas siguen disponibles.
- Cola kernel de dos ranuras de 480 tramas. Se evita inicializar dos veces las ranuras, que ya se limpian al liberarlas o purgarlas. La captura rellena con ceros únicamente la parte sin PCM válido. El banco de una hora verifica bloques parciales y el silencio, y el de D6 cubre mapa y cursor de revocación. Conserva IOCTL ABI v1.
- Tres instancias locales y tres trabajadores fijos del broker. Cada hilo tiene su propio evento de cancelación de sesión, buffer y conexión. Rechazo temprano de sesiones ajenas, espera de reconexión de 10 ms y rechazo de cuerpos malformados antes de operaciones costosas. Las instancias se crean antes de publicar RUNNING, con la primera instancia protegida y los permisos D6. El objeto de control exclusivo mantiene un solo productor. Una autenticación lenta de otra conexión puede coexistir con la activa. Si se ocupan los tres huecos, aún es posible denegar servicio a nuevos clientes. WTS, archivos, SCM e IOCTL síncrono siguen dependiendo de plazos del SO. Los 50 ms de arrendamiento de productor y los 500 ms de ruta permanecen vigentes.
- IPC de laboratorio `\\.\pipe\AudioControl.VirtualBroker.v2`. Cuerpo LE de 52–1.012 B y sufijo de 32 B. Primera QUERY autenticada por D6 establece una clave aleatoria de 256 bits, sin devolverla en la respuesta. A partir del siguiente mensaje se exige HMAC-SHA256 sobre contador LE64 implícito (1, 2, …) y cuerpo exacto. Contador estrictamente incremental, comparación de los 32 bytes, limpieza y cierre al fallar, sin reintento. Se conserva autenticación OS del último escritor, PID, cuenta, sesión, ruta y token en cada mensaje. Las pruebas nativas y gestionadas comparten vector y utilizan los mismos componentes en el auxiliar interop. El prefijo v2 rechaza clientes antiguos por incompatibilidad de la tubería. Requiere desplegar conjuntamente cliente y broker.
- Una copia del handle después de establecer la clave carece de prueba para crear un mensaje nuevo. Una delegación previa a la QUERY, la cesión de la clave o el control del proceso aprobado siguen fuera de la garantía. Un tercero podría interrumpir una conexión delegada. El receptor de captura estándar continúa sujeto a permisos de Windows y puede guardar muestras ya leídas. No se amplía autorización de voz real.
- F12/F13 permanecen en usuario, con los tres hashes D6 cotejados. Sin dependencias nuevas ni DLL de DSP en el SYS. La prueba de posesión usa CNG/IncrementalHash existentes. [CNG reusable hash](https://learn.microsoft.com/en-us/windows/win32/api/bcrypt/nf-bcrypt-bcryptcreatehash) y [seguridad de tuberías](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights).

## Comparación repetible

Tres pruebas aisladas `tests/benchmark-final-{1,2,3}.trx` con calentamiento de ambos caminos, orden alternado, 1.200 paquetes de 10 ms, misma señal y mismo banco gestionado. Se utiliza el ejecutable offline D6 original y el D7 con HMAC. Medianas de tres ejecuciones, excepto percentiles que coinciden en las tres.

| Métrica | D6 | D7 |
|---|---:|---:|
| Edad virtual admisión → publicación p50/p95/p99 | 50/50/50 ms | 30/30/30 ms |
| Edad virtual máxima | 60 ms | 40 ms |
| Llamadas de IPC | 2.451 | 1.251 |
| Tiempo de pared | 116,95 ms | 99,16 ms |
| CPU del proceso de pruebas | 171,88 ms | 109,38 ms |
| Bytes asignados en hilo del banco | 3.028.128 | 2.186.632 |
| RSS del proceso de pruebas | 126.431.232 B | 126.259.200 B |
| Pico RSS del auxiliar nativo | 4.153.344 B | 4.726.784 B |
| Tramas admitidas y publicadas | 576.000 | 576.000 |
| Descartes y pico PCM | 0 / 3.805 | 0 / 3.805 |

Reducción del 40 % en p95 virtual, 49 % de llamadas, 15 % de pared y 28 % de asignaciones del banco. CPU gestionada aproximadamente 36 % menor en estas muestras, sensible a planificación y resolución de contadores. El auxiliar nativo ocupa aproximadamente 0,55 MiB adicionales. Su CPU se mide en intervalos de 15,625 ms y no permite una comparación firme para 12 s virtuales. El banco incluye administración de IPC de procesos, buffers, tareas y aserciones. Las asignaciones acumuladas del banco de transporte no corresponden al hilo de captura. Las pruebas de cadena DSP miden ese camino por separado y exigen 0 B.

## Resultados finales y riesgos

| Evidencia local bajo `artifacts/rc8c-d7` | Resultado |
|---|---|
| `tests/release-final.trx`, `release-final.log` | 734/734 Release, 46 s, 0 errores/avisos de compilador. Incluye autorización, replay, expiración, créditos y deriva ±500 ppm. El relé optativo se ejecutó por separado. |
| `tests/baseline-endurance.trx`, `tests/endurance-final.trx`, `tests/alloc-{before,final}-*.trx`, `tests/baseline-trace-full.trx` | 24/24 repeticiones finales, 12 con compilación por niveles activada y 12 desactivada como contraste diagnóstico. Ambos modos DSP de 360.000 paquetes con 0 B y cero descartes/discontinuidades. En D6, 12,65/13,33 s de pared. D7 final, 14,52/16,42 s. p99 0,0704/0,0618 → 0,0716/0,0759 ms, max 2,053/1,688 → 2,455/1,823 ms (convencional/aislamiento). El código DSP es idéntico; existe variación desfavorable en esta medición y no se atribuye una aceleración al DSP. |
| `tests/relay-hour-final.trx` | 3.600 s virtuales, 11,02 s de pared, 172.800.000 tramas admitidas/publicadas, 0 descartes, p50/p95/p99 30 ms, max 40 ms. CPU banco 22,48 s y auxiliar 2,44 s; RSS 137.375.744 B y pico 4.726.784 B. Asignaciones acumuladas del hilo del banco 452.692.408 B, con temporizadores, IPC y aserciones; el banco de DSP continúa en 0 B. |
| `tests/low-latency.trx` y `tests/release-final.trx` | Hora virtual gestionada, cola con p50/p95/p99 de edad 20 ms, máxima 30 ms, 0 descartes, dos bloques de cebado. Resultado aislado en 1,87 s de pared. |
| `tests/baseline-full.trx`, `tests/release-final.trx` | F12/F13 simultáneos, relé posprocesado 643.200 tramas, 0 descartes de transporte. p99 DSP 1,671 → 1,052 ms, ERLE 43,85 → 43,54 dB, voz retenida 99,79 → 99,80 %. Retardo fijo 5.232 muestras. Sin descartes de workers antes del fallo inducido; recuperación F13 790 → 840 ms y 23 → 28 descartes acumulados tras dicho fallo. Umbrales de regresión superados. Medidas temporales de planificación del banco, pendientes de repetición en ejecución Windows. |
| `driver/result.json`, `driver/asan.log` | Release x64 reproducible, SHA-256 `AA99EEDB699D2CFD8BDD2C698F7136FFD06BD0E52A290B6F80C2FD60B9A70AC1` en dos reconstrucciones. 0 avisos/errores, WDK recomendado, InfVerif /h y /w, Inf2Cat y ApiValidator Universal PASS. 1.113.952 aserciones, 10.000 mensajes malformados, 1.000 ciclos y 300 carreras concurrentes. Una hora virtual de períodos completos/parciales, 86.580.000 tramas admitidas/publicadas, 0 descartes. ASan en usuario PASS. SYS/CAT sin firma. |
| `native-final/result.json`, `native-final/broker-asan.log`, `native-final/broker-pe.log` | Broker Release x64, MSVC /analyze /W4 /WX, 8.185 aserciones, 1.000 desconexiones y 300 carreras de propietario, ASan PASS. SHA-256 `EB15F2F8D1C11170E966872299BE2BA4C61535B042E1D40730CA162D1F760556`. CFG, NX y carga de DLL System32. Manifiesto cliente de 320 B. |
| `clang-driver.log`, `clang-broker.log` | clang-tidy 19.1.5 sobre las cuatro unidades driver y Service.cpp. Reglas clang-analyzer core/C++/deadcode y bugprone de tamaño, memset, bucle y uso tras mover. Cuatro avisos visibles en cabeceras Microsoft (ntddk.h, memory, xmemory), sin diagnósticos propios en la selección. |

El veredicto sigue siendo CONDITIONAL por la causa del fallo intermitente aún sin reproducir, la posible saturación de las tres instancias, la delegación previa a la QUERY y la ausencia de ejecución real de Windows. El banco offline verifica la exclusividad modelada, la ABI y el HMAC. La latencia DPC y la concurrencia de PortCls, el servicio real, las ACL y la revocación en presencia de handles duplicados requieren VM. Mantener todos los bloqueos D6 de firma, licencia y plataforma.

## Reproducción offline

Desde la raíz del candidato, con WDK/SDK y activos locales ya preparados, directorios de salida nuevos. Los comandos ejecutan los bancos offline, compilan el servicio y generan su manifiesto de diez archivos. Consultar requisitos de herramientas y hashes de activos D6 antes de reutilizarlos.

```powershell
dotnet restore AudioControl.slnx
dotnet build AudioControl.slnx -c Release --no-restore
dotnet build AudioControl.App -c Release --no-restore -p:ValidationDistribution=true -p:DefineConstants=AUDIOCONTROL_VALIDATION --output ./artifacts/rc8c-d7/validation-client
# Copiar los directorios F12 y F13 verificados de la campaña D6 al cliente de validación.
.\drivers\AudioControlVirtual\compilar.ps1 -OutputDirectory ./artifacts/rc8c-d7/driver -VerifyReproducibility -AddressSanitizer
.\drivers\AudioControlVirtual\Broker\compilar.ps1 -OutputDirectory ./artifacts/rc8c-d7/native-final -AddressSanitizer -AppDirectory ./artifacts/rc8c-d7/validation-client
$env:AUDIOCONTROL_D5_NATIVE_BROKER = (Resolve-Path ./artifacts/rc8c-d7/native-final/BrokerTests.exe).Path
$env:AUDIOCONTROL_D7_BASELINE_BROKER = (Resolve-Path ./artifacts/rc8c-d6/native/BrokerTests.exe).Path
$env:AUDIOCONTROL_RC8C_NATIVE_WORKER = (Resolve-Path ./artifacts/rc8c-d7/validation-client/AudioControl.App.exe).Path
$env:AUDIOCONTROL_RC8C_MMDEVICE_PASSIVE = '1'
$env:AUDIOCONTROL_F13_REALTIME = '0'
$env:AUDIOCONTROL_D7_ALLOC_TRACE = '1'
dotnet test AudioControl.slnx -c Release --no-build --no-restore
$env:AUDIOCONTROL_9F_STRESS = '1'
dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~FullChainBudgetAndSyntheticEndurance
Remove-Item Env:AUDIOCONTROL_9F_STRESS
$env:AUDIOCONTROL_D7_RELAY_HOUR = '1'
dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter FullyQualifiedName~AuthenticatedNativeRelayEndurance
Remove-Item Env:AUDIOCONTROL_D7_RELAY_HOUR
# Repetir DriverLatencyAndCallBudgetCompared en tres procesos, alternando AUDIOCONTROL_D7_REVERSE_BENCHMARK entre 1 y 0.
```

## Validación reproducible en VM aislada

La ejecución del controlador y del servicio queda condicionada a autorización específica y paquete firmado aceptado. Usar invitado Windows 11 x64 licenciado, desechable y aislado, con vTPM, Secure Boot y HVCI efectivos. Sin entrada física, audio redirigido, carpetas compartidas o cuentas reales. Instantánea en frío. El propietario aprovisionará exclusivamente en el invitado la versión firmada y el servicio manual LocalService con SID restringido. Seguir las credenciales, permisos y ruta exacta de [D6](AUDIT-D6.md). Conservar un manifiesto de hashes de todo el conjunto, incluidos activos F12/F13. Registrar el ID de VM y compilación del invitado.

| Campaña | Procedimiento y criterio de salida |
|---|---|
| Preflight | En invitado, comprobar `Confirm-SecureBootUEFI`, `Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard`, hashes y firma del paquete y la imagen cargada. `sc.exe qc AudioControlVirtualBroker`, `sc.exe qsidtype AudioControlVirtualBroker`, `sc.exe qprivs AudioControlVirtualBroker`, `sc.exe sdshow AudioControlVirtualBroker`. Cotejar ACL de proceso, directorios y tubería v2. Exigir configuración D6 y 10 hashes del cliente, sin privilegios adicionales ni módulos inesperados. |
| Audio inicial | Enumerar el par y los roles con MMDevice antes y después. Capturar únicamente desde el endpoint virtual en un receptor sintético autorizado. Ausencia de productor, consentimiento cancelado, PAUSE y render aislado deben dar silencio. Arrancar cliente privado con `--validate-microphone --validate-virtual-driver`, elegir consentir explícitamente. Correlacionar marcador por bloque con la salida autorizada y medir edad y jitter. Exigir <100 ms de edad de PCM al publicar, cero descartes nominales y roles intactos. |
| IPC y saturación | Instrumentar cliente de pruebas en invitado. Mantener dos conexiones ajenas de la consola sin enviar y comprobar conexión genuina por el tercer hueco. Saturar los tres, cerrar y comprobar recuperación con consentimiento nuevo. Acreditar rechazo temprano de otra sesión, cliente falso, mensaje de 1.045 B, modificación y repetición de HMAC, handle duplicado tras QUERY sin clave. Identificar experimentalmente qué ocurre con delegación antes de QUERY. Si aparece PCM no autorizado, detener la campaña. |
| Concurrencia y revocación | Ejecutar al menos 100 ciclos simultáneos de conexión, caída y cierre de procesos, cancelación solapada, sesión bloqueada/usuario conmutado, suspensión y retirada PnP. Verificar un solo IOCTL propietario, eventos drenados, ausencia de nueva publicación tras revocación y silencio por vencimiento de productor 50 ms. Probar lectura detenida y backpressure, silencio inmediato del déficit, ausencia de rearmado automático y borrado del mapa. |
| Rendimiento | Comparar D6 y D7 en el mismo invitado si ambos paquetes firmados están disponibles. Ejecutar misma secuencia y 60 min de reloj real con marcador sintético y F12/F13. Registrar p50/p95/p99/max de latencia por correlación, CPU por proceso, RSS, memoria privada, handles/hilos, pool y tiempo DPC a intervalos de 1 s. Correlacionar contadores de admitidas/publicadas/descartadas con el receptor. Medir sin instrumentación intensiva y repetir bajo instrumentación. Requerir colas acotadas, cero pérdidas nominales, ausencia de crecimiento sostenido, voz/eco en los umbrales existentes. Los porcentajes del banco acelerado sirven de referencia. |
| Plataforma | Driver Verifier y HLK exclusivamente en la campaña de VM aprobada. Acreditar IRQL, temporizadores, MDL, retirada, cierre concurrente, pool NX y HVCI real. Ante error de memoria, privilegios, aislamiento o silencio, detener y retornar al snapshot. |

Guardar TRX offline, hashes y trazas del invitado depuradas. Restaurar la instantánea al finalizar, incluidas campañas fallidas. La firma de distribución, la seguridad efectiva, las mediciones de Windows y la confidencialidad de receptores siguen pendientes. Coste incremental 0 € en este bloque.
