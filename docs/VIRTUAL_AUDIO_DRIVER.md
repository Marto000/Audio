# RC8C-D1 · Controlador de audio virtual propio

**Decisión propuesta · 17/12/2026 · base `8d0eeb4` · Windows 11 x64.** Viable para modelar sin coste. Carga y distribución bloqueadas. Investigación documental y lectura de código y herramientas locales. Sin implementación, instalación, ejecución de controladores, cambios de Windows ni audio real.

## RC8C-D8 · Firma y validación segura

**CONDITIONAL para desarrollo sintético.** La [auditoría de HMAC, costes, licencias y matriz de VM](../drivers/AudioControlVirtual/SIGNING-D8.md) actualiza las decisiones de D1–D7. Se mantiene IPC v2. CAT, SYS y broker siguen sin firma. La carga requiere autorización, paquete aceptado y laboratorio con Secure Boot e integridad de memoria efectivos. Distribución comercial pendiente de elegibilidad, licencias y WHCP.

## RC8C-D7 · Estabilidad y rendimiento

**CONDITIONAL para laboratorio sintético.** La [comparación, investigación de asignaciones y procedimiento de VM](../drivers/AudioControlVirtual/PERFORMANCE-D7.md) documentan la revisión del árbol D6 consolidado. El backend propietario usa prellenado de 25 ms, créditos conservadores y el IPC local v2 con prueba de posesión por mensaje. Tres conexiones de servicio acotadas mantienen la exclusividad del productor IOCTL. Siguen vigentes los plazos, el consentimiento y la purga de D6. Actualizar conjuntamente cliente e intermediario y regenerar los manifiestos.

## RC8C-D6 · Revisión de seguridad sobre `3a4cfb9`

**CONDITIONAL para laboratorio sintético.** La [auditoría, correcciones y matriz de VM](../drivers/AudioControlVirtual/AUDIT-D6.md) sustituyen los criterios operativos anteriores. D6 exige el manifiesto de diez archivos, servicio manual con ruta entrecomillada, coincidencia de cuenta de consola y purga de la captura pendiente al revocar. La firma aceptada, la autorización expresa y las pruebas de Windows siguen pendientes. Los resultados D1–D5 son históricos.

## RC8C-D5 · Intermediario y backend experimental

**18/12/2026 · base `82cf2250d76e508ce1b6c9640eecaa336ea5dba8` · compilación y transporte sintético PASS.** Servicio nativo propio de SCM con identidad LocalService y SID restringido, DACL de tubería y objeto de proceso, verificación mutua de identidad, sesión activa y manifiestos de hash del cliente y controlador. Reutiliza el IOCTL D4 y añade el cliente IPC gestionado, el transporte PCM RC8C, consentimiento de un solo uso, controles ES/EN y diagnósticos. La fuente y referencia de este bloque son sintéticas, con F12/F13 en usuario; VB-CABLE y simulación anteriores conservados. Activación privada de desarrollo o validación con ambas opciones `--validate-microphone --validate-virtual-driver`.

El banco nativo y gestionado interoperan con la cola C++ D4 en un proceso auxiliar, con 576.000 tramas sintéticas y 643.200 del relé combinado F12/F13 sin descartes de transporte. El script compila Release x64 el servicio y el banco con análisis estático, y genera el manifiesto local del cliente. El servicio real y el controlador permanecen sin instalar ni cargar. La autenticación efectiva, la negociación del receptor, el aislamiento de producción, PnP, HVCI y Secure Boot quedan pendientes de la VM autorizada y del paquete firmado. La captura estándar conserva los permisos de Windows y el productor privado se vincula a la sesión activa. Los requisitos, riesgos, pruebas y evidencia están en [RC8C-D5](../drivers/AudioControlVirtual/Broker/README.md).

## RC8C-D4 · Controlador nativo experimental

**18/12/2026 · base `dcff5cd0bc93f7193f838b1794c764e1819e186d` y parche D3 · PASS de compilación y simulación.** El banco D3 aportado contiene las dos compilaciones Release x64 de referencia, 0 errores/avisos y ApiValidator Universal. Verificados los pins oficiales de SysVAD y WIL. Se localizó InfVerif 10.0.26100.6584 en `Tools\10.0.26100.0\x64` del WDK instalado. Las observaciones de ausencia del kit que figuran en D1 y en la preparación inicial D3 son históricas.

La implementación autorizada D4 está en [drivers/AudioControlVirtual](../drivers/AudioControlVirtual/README.md). Incluye dos extremos PortCls/WaveRT independientes con identificadores propios, cola PCM de dos ranuras, IOCTL v1 privados y una DACL de servicio con validación de token, proceso, sesión 0, apertura y generación. El protocolo añade REFRESH_ROUTE para renovar el permiso de ruta. El cliente de transporte está disponible para un futuro intermediario restringido. La aplicación, F12/F13, el consentimiento por sesión de usuario y la identidad mutua del intermediario siguen en modo usuario.

Dos reconstrucciones Release x64 han producido el mismo SYS de 38.400 B, con cero errores/avisos y análisis WDK recomendado. InfVerif /h y /w, Inf2Cat y ApiValidator PASS. Banco de protocolo nativo 19.505 aserciones, repetición ASan PASS y regresión gestionada 718/718. El paquete experimental local tiene SYS y CAT sin firma. La carga, negociación MMDevice, seguridad efectiva, DPC/PnP, HVCI y Secure Boot quedan pendientes de la campaña autorizada en VM. Diseño, evidencia, dependencias, límites y plan de validación en el README del controlador.


## RC8C-D3 · Preparación del entorno nativo

**18/12/2026 · base `dcff5cd0bc93f7193f838b1794c764e1819e186d` · investigación completada, compilación bloqueada.** Inventario de solo lectura y preparación de `scripts/preparar-wdk.ps1`. Coste adicional 0 €. La evidencia del equipo está en `artifacts/rc8c-d3/inventario.json`.

| Componente | Evidencia y decisión |
|---|---|
| Visual Studio | Community 2022 17.14.46, compilación 17.14.37930.15. Instancia completa. Reutilizar. |
| MSVC | v143 14.44.35207, cl x64 19.44.35230.0. Compilador disponible. Faltan ATL x64 y bibliotecas x64 con mitigaciones Spectre de MSVC y ATL. |
| SDK | Instalados 10.0.26100.9457 y 10.0.28000.2957, corroborados por productos registrados y versiones de rc/midl. Seleccionar `WindowsTargetPlatformVersion=10.0.26100.0` y conservar 26100.9457. |
| WDK | No figura como producto instalado. Faltan cabecera y biblioteca PortCls, targets MSBuild, InfVerif e Inf2Cat en las rutas comprobadas. Seleccionar WDK **10.0.26100.6584**, oficialmente compatible con VS 2022. |
| Integración VS | `Component.Microsoft.Windows.DriverKit` ausente. El workload NativeDesktop tampoco figura instalado, aunque el componente individual C++ x64 sí. |
| Host | Registro Windows 26H2, compilación 26300.10251. CIM deniega consulta de virtualización y Device Guard al usuario actual. Estado de Hyper-V/HVCI del host sin acreditar. |

Microsoft enumera 26100.6584 para VS 2022 y 28000.3231 para VS 2026. La coincidencia exigida entre SDK y WDK es la compilación 26100. Los QFE pueden diferir salvo dependencia de funcionalidad presente únicamente en un QFE posterior. Esto permite conservar el SDK actualizado y evita sustituirlo por un QFE anterior. La combinación elegida aún requiere una compilación real de confirmación. [Matriz de kits](https://learn.microsoft.com/en-us/windows-hardware/drivers/other-wdk-downloads) · [Reglas de versiones](https://learn.microsoft.com/en-us/windows-hardware/drivers/download-the-wdk).

### Fuentes y licencias

- SysVAD fijado a [1fd430c78971c31b624b0773bbea825d8b480d55](https://github.com/microsoft/Windows-driver-samples/commit/1fd430c78971c31b624b0773bbea825d8b480d55), cambio oficial a C++17. Su [árbol fija WIL](https://github.com/microsoft/Windows-driver-samples/tree/1fd430c78971c31b624b0773bbea825d8b480d55) en [3c00e7f1d8cf9930bbb8e5be3ef0df65c84e8928](https://github.com/microsoft/wil/tree/3c00e7f1d8cf9930bbb8e5be3ef0df65c84e8928). El pin es una referencia comprobada documentalmente, pendiente de acreditar compilación. Se descargará exclusivamente desde los repositorios Microsoft.
- Conservar [MS-PL de la revisión](https://github.com/microsoft/Windows-driver-samples/blob/1fd430c78971c31b624b0773bbea825d8b480d55/LICENSE), avisos por archivo, atribuciones y condiciones de patentes. Los derivados comerciales binarios pueden distribuirse bajo condiciones compatibles. La fuente cubierta distribuida conserva MS-PL. [WIL MIT de la revisión](https://github.com/microsoft/wil/blob/3c00e7f1d8cf9930bbb8e5be3ef0df65c84e8928/LICENSE) exige conservar avisos y licencia. El script verifica ambas revisiones y orígenes, rechaza modificaciones y obtiene hashes de las licencias. Antes de importar código, inventariar también sus dependencias y avisos específicos.
- [Community 2022](https://visualstudio.microsoft.com/license-terms/vs2022-ga-community/) y [criterios de uso](https://visualstudio.microsoft.com/vs/community/) permiten el desarrollo propio de aplicaciones comerciales para un desarrollador individual. Las organizaciones no empresariales tienen límite de cinco usuarios y las empresariales restricciones adicionales. La elegibilidad del titular sigue pendiente. Los componentes SDK redistribuibles están delimitados por la licencia del SDK y sus listas REDIST.
- Alternativa oficial portátil **EWDK 26100.6584 para VS 2022**, accesible en la misma tabla de kits. Sus [términos de licencia específicos para VS 2022](https://learn.microsoft.com/en-us/legal/windows/hardware/enterprise-wdk-license-2022) permiten uso para diseñar, desarrollar y probar controladores propios y componentes DCHU, sujetos al contrato, y limitan la redistribución a los componentes autorizados. Es una alternativa si conviene evitar integrar nuevas herramientas en VS. El contrato exacto del instalador WDK independiente se comprobará al obtenerlo. El paquete NuGet identificado en D1 sigue excluido por sus términos preliminares. La firma de distribución, elegibilidad HLK y certificado EV conservan las condiciones de D1.

### Comandos del propietario para completar requisitos

La ruta preferida conserva el VS y SDK actuales. En una sesión posterior autorizada para instalar herramientas de desarrollo, abrir el modificador de Visual Studio con los componentes identificados en el [catálogo oficial](https://learn.microsoft.com/en-us/visualstudio/install/workload-component-id-vs-community?view=vs-2022). Revisar los cambios propuestos antes de confirmarlos. El instalador puede solicitar permisos administrativos del propietario. El script D3 no lo ejecuta.

```powershell
$vs = 'C:\Program Files\Microsoft Visual Studio\2022\Community'
$installer = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\setup.exe"
& $installer modify --installPath $vs --add Microsoft.VisualStudio.Workload.NativeDesktop --add Microsoft.VisualStudio.Component.VC.ATL --add Microsoft.VisualStudio.Component.VC.14.44.17.14.ATL.Spectre --add Microsoft.VisualStudio.Component.VC.14.44.17.14.x86.x64.Spectre --add Component.Microsoft.Windows.DriverKit
```

Descargar **solo el WDK 26100.6584** de la [fila 25H2 de Microsoft](https://learn.microsoft.com/en-us/windows-hardware/drivers/other-wdk-downloads), [enlace de descarga oficial](https://go.microsoft.com/fwlink/?linkid=2335869). No es necesario reinstalar el SDK. Comprobar el instalador descargado desde el directorio correspondiente.

```powershell
Get-AuthenticodeSignature .\wdksetup.exe | Format-List Status,SignerCertificate
# Tras confirmar firma Microsoft valida y condiciones de licencia:
& .\wdksetup.exe
```

El README histórico de SysVAD enumera ATL y MSVC v142 (14.29-16.11), con y sin Spectre. Para la primera compilación de referencia se prueban exclusivamente EndpointsCommon y TabletAudioSample, cuyo miniport usa el toolset WindowsKernelModeDriver10.0, fijando MSVC v143. La solución completa y sus APO quedan fuera del ensayo. Si la compilación demuestra una dependencia efectiva de v142, los componentes adicionales son `Microsoft.VisualStudio.Component.VC.14.29.16.11.x86.x64`, `Microsoft.VisualStudio.Component.VC.14.29.16.11.x86.x64.Spectre`, `Microsoft.VisualStudio.Component.VC.14.29.16.11.ATL` y `Microsoft.VisualStudio.Component.VC.14.29.16.11.ATL.Spectre`. Se pueden añadir al mismo comando con `--add` antes de repetir. [README fijado](https://github.com/microsoft/Windows-driver-samples/blob/1fd430c78971c31b624b0773bbea825d8b480d55/audio/sysvad/README.md).

### Preparación y compilación reproducibles

Desde la raíz del proyecto. El script por defecto inventaría. `-FetchSource` crea un checkout aislado de los dos repositorios oficiales y comprueba los pins. `-BuildBaseline` exige el WDK seleccionado, VS 17.14, integración y ficheros de MSVC/SDK. Compila los dos proyectos Release x64 con MSBuild, genera logs y SHA-256 del SYS. Usa reconstrucción y `SignMode=Off` para obtener un artefacto de compilación sin firma. [Compilación WDK](https://learn.microsoft.com/en-us/windows-hardware/drivers/develop/building-a-driver) · [Sign Mode Off](https://learn.microsoft.com/en-us/windows-hardware/drivers/develop/driver-signing-properties).

```powershell
.\scripts\preparar-wdk.ps1
.\scripts\preparar-wdk.ps1 -FetchSource
.\scripts\preparar-wdk.ps1 -BuildBaseline
```

Si una descarga parcial falla, elegir otro directorio de trabajo mediante `-SourceDirectory` y repetir la preparación. El compilador fijado es el instalado actualmente. Si se actualiza al añadir componentes, revisar su versión y ajustar el pin con evidencia antes de ejecutar el banco.

**Resultado local.** No se ha descargado ni compilado SysVAD porque faltan los requisitos nativos. El parser PowerShell confirmó cero errores. Windows PowerShell rechazó la invocación del archivo por su política efectiva Restricted. Se ejecutó el contenido de auditoría como comandos interactivos de solo lectura, con código 0, y se verificó que la petición de compilación termina con código 1 antes de descargar o compilar al faltar requisitos. Evidencia detallada en `artifacts/rc8c-d3/preparacion-audit.json`. La ejecución del archivo y las ramas de descarga/compilación quedan pendientes de una sesión y un entorno compatibles. No se modificó ninguna política. No hay SYS, CAT ni resultados de compilación que declarar.

### VM de validación futura

Conservar estrategia D1. Invitado Windows 11 25H2 x64 licenciado, Hyper-V generación 2, Secure Boot, vTPM 2.0 y HVCI efectivo. Mínimos del invitado 2 vCPU, 4 GB RAM y 64 GB disco; reservar 4 vCPU, 8 GB y 80 GB si el host lo permite. Consola básica, sin redirección de audio ni dispositivos físicos, red externa o credenciales reales. Punto de retorno limpio y almacenamiento de trazas fuera del invitado tras depuración. [Requisitos Windows 11](https://learn.microsoft.com/en-us/windows/whats-new/windows-11-requirements) · [HVCI en VM](https://learn.microsoft.com/en-us/windows/security/hardware-security/enable-virtualization-based-protection-of-code-integrity).

Antes de una campaña posterior, registrar edición/build, `Confirm-SecureBootUEFI`, `Get-Tpm` y `Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard` en la VM. Exigir Secure Boot y TPM activos, VBS en ejecución y valor 2 en SecurityServicesRunning (integridad de memoria). Verificar firma Microsoft aceptada y autorización de prueba antes de cualquier carga. Si falta firma o licencia, la prueba de ejecución queda bloqueada.

## RC8C-D2 · Protocolo en modo usuario

El modelo experimental implementa D1 en `AudioControl.Audio/VirtualDriverProtocol.cs` y `VirtualDriverModel.cs`. El banco `AudioControl.Tests/VirtualDriverModelTests.cs` utiliza la cola, conversión, reloj y corrección de deriva de RC8C, y ejecuta la entrega pos-DSP con un marcador sintético. `VirtualDriverProtocolTests.cs` verifica el formato binario. El modelo se ejercita exclusivamente con el banco automatizado.

- Cuatro identidades simuladas por referencia representan autoridad de consentimiento, productor, intermediario y receptor. Cada apertura tiene una capacidad independiente. Un intento exige la confirmación explícita de la autoridad, ambos extremos abiertos y captura RUN. El consentimiento caduca, se consume al armar y queda invalidado por parada, pérdida, fallo de protocolo del propietario o cambio de ruta. Un evento tardío ligado a otra apertura carece de efecto. Para recuperar se requiere una nueva apertura y confirmación.
- El reloj virtual monotónico emplea unidades de 100 ns y calcula posición absoluta a 48 kHz. PAUSE congela la posición, STOP y retirada eliminan la sesión. La lectura publica un paquete completo de 480 tramas cuando corresponde. Un despertar tardío cuenta periodos perdidos y purga muestras pendientes. El render público descarta PCM estéreo sin enlace con la captura.
- Dos ranuras PCM16 preasignadas de 960 B cada una. Una ranura parcial ocupa su crédito hasta terminar. El monitor serializa copia acotada, admisión, revocación y publicación. La sobrecarga rechaza el bloque completo, cuenta tramas rechazadas y revoca el intento, con limpieza de las tramas ya admitidas. Ante déficit se rellenan los huecos con ceros. Los plazos de admisión, ruta y productor se evalúan antes de publicar, incluido el caso de igualdad con el vencimiento. El arrendamiento del productor es de 50 ms y el de ruta de 500 ms, con renovación explícita por la autoridad.
- El modelo usa la memoria del llamante para el paquete de captura, sin simular páginas WaveRT, MDL ni DPC. Las identidades son capacidades de objetos del mismo proceso. Las copias bajo monitor y las comprobaciones de cancelación establecen un orden de publicación en el modelo. Quedan por acreditar en D3/D4 la identidad Windows, IPC real, ACL, control WDM, sincronización a IRQL elevado, limpieza PnP y seguridad del kernel. El lector ya podría haber recibido un paquete publicado antes de la revocación.

### ABI v1 implementada

Los códigos de operación internos `0x800–0x803` representan QUERY, ARM, SUBMIT y REVOKE respectivamente. La codificación CTL_CODE de Windows quedará para D3. Los campos se codifican explícitamente en little endian, sin depender de alineación de estructuras de C#.

| Offset | Tamaño | Solicitud de 48 B |
|---|---:|---|
| 0, 2 | 2 + 2 | Versión 1, tamaño 48 |
| 4 | 4 | Bit 0 silencio, restantes reservados |
| 8, 16 | 8 + 8 | Generación y secuencia, ambas positivas para SUBMIT |
| 24, 32 | 8 + 8 | Admisión y vencimiento absolutos de 100 ns, intervalo positivo de hasta 100 ms |
| 40, 44 | 4 + 4 | Tramas de 1 a 480 y bytes de carga, exactamente 2 por trama o cero para silencio |
| 48 | 0–960 | PCM16 mono LE |

QUERY y ARM requieren todos los campos posteriores al tamaño a cero. REVOKE contiene la generación de la apertura armada y los demás campos a cero. El máximo de solicitud es 1.008 B. Se rechazan tamaños no exactos, operaciones y flags desconocidos, versiones incompatibles, secuencia repetida o con salto, generación ajena, admisión futura y plazos vencidos. La generación nunca concede derechos. El código de resultado se devuelve aparte. Toda operación exitosa devuelve exactamente 112 B de estado, sin PCM.

| Offset | Contenido de respuesta |
|---|---|
| 0, 2, 4 | Versión u16, tamaño u16, flags u32 (bit 0 RUN, bit 1 armado) |
| 8, 16 | Instancia y generación de la apertura u64 |
| 24, 28 | Créditos en tramas reservables y tramas pendientes reales u32 |
| 32, 40 | Posición de captura en tramas y tiempo actual u64 |
| 48, 56, 64 | Tramas admitidas, publicadas desde el productor y descartadas tras admisión u64 |
| 72, 80, 88 | Tramas de déficit, rechazadas por saturación y periodos omitidos expresados en tramas u64 |
| 96, 104 | Vencimientos de ruta y productor u64 |

Los contadores acumulan desde la creación de la instancia. El silencio solicitado cuenta como trama admitida y publicada. La identidad y el handle se verifican antes de examinar un mensaje. Un resultado fallido con respuesta del tamaño previsto deja sus 112 B a cero. El contador de paquete de captura tiene wrap de 32 bits y la posición lineal de 64 bits sigue avanzando.

### Validación reproducible

Desde la raíz del código consolidado, con las dependencias actuales restauradas. Todos los casos D2 utilizan exclusivamente memoria y reloj virtual.

```powershell
dotnet test AudioControl.Tests -c Release --no-restore --filter 'FullyQualifiedName~VirtualDriver'
dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter 'FullyQualifiedName~ReportsSimulatedPerformance' --logger 'console;verbosity=detailed'
dotnet test AudioControl.slnx -c Release --no-build --no-restore
```

La campaña cubre formato LE, truncamientos, valores límite, 10.000 mensajes aleatorios de versión incompatible, mensajes ajenos, repetición, saturación, expiración, reloj regresivo y wrap, pausa, caída, cancelación, concurrencia, recuperación y 1.000 ciclos.

**Cierre D2 · PASS experimental.** Compilación Release con 0 avisos y errores, 54/54 casos D2, 70/70 pruebas dirigidas de RC8C y 718/718 de la suite completa en 46 s. Los ensayos de 120 s a 0 y ±500 ppm conservaron la ocupación nominal de RC8C entre 10 y 90 ms tras cebado, sin descartes. Los ensayos de 35 s a ±2.000 ppm mantuvieron las colas acotadas con corrección saturada en ±1.250 ppm. El caso de -2.000 ppm bajó de 10 ms de ocupación, límite definido para el régimen nominal. La deriva sostenida fuera del margen puede agotar la cola.

| Medición aislada · 120 s virtuales, +500 ppm | Resultado |
|---|---:|
| Edad de la trama más antigua por bloque desde admisión hasta lectura p50 / p95 / p99 | 50 / 60 / 60 ms |
| Marcador de ganancia +6 dB, ensayo separado a 0 ppm | 50 ms |
| CPU total del proceso de pruebas / tiempo real de ejecución medido | 375,0 / 294,5 ms |
| Asignación total en el hilo del banco | 68.504 B |
| Memoria privada del proceso / incremento observado | 78.331.904 / 1.654.784 B |
| Memoria residente del proceso | 124.764.160 B |
| Descartes de entrada, cola, protocolo y saturación | 0 |
| Tramas de silencio de cebado de RC8C / déficit inicial del receptor | 1.920 / 480 |

El percentil incluye el periodo del receptor simulado y excluye el cebado explícito. CPU y memoria del proceso incluyen el ejecutor de pruebas. El tiempo virtual avanza sin esperas del sistema. El modelo tiene 1.920 B de PCM en sus dos ranuras. Las cifras no acreditan plazos en tiempo real de Windows, memoria no paginada, protección de kernel ni latencia física.

La regresión incluyó las suscripciones MMDevice pasivas y el banco de coexistencia nativa F12/F13 con señales sintéticas. Se compiló un host del código consolidado con `dotnet build AudioControl.App -c Release --no-restore -p:ValidationDistribution=true -p:DefineConstants=AUDIOCONTROL_VALIDATION --output ../worker`. Se reutilizaron la DLL F12, modelo y DLL F13 de RC8C con los SHA-256 documentados en [RC8C](VIRTUAL_MICROPHONE.md). Se fijó `AUDIOCONTROL_RC8C_NATIVE_WORKER` a la ruta absoluta de ese host y `AUDIOCONTROL_RC8C_MMDEVICE_PASSIVE=1` al ejecutar los grupos RC8C y Release. El ensayo dirigido observó 368 bloques conjuntos, p99 de procesamiento de 1,129 ms, 5.232 muestras de retardo de cadena y recuperación en 760 ms tras terminar F13, con cero descartes previos al fallo. La suite repitió 367 bloques conjuntos y recuperación en 770 ms. Solo se ejecutaron auxiliares con entrada sintética. Registros `artifacts/rc8c-d2/{d2-final,rc8c-regression,release,performance}.trx`.

**Pendientes.** Mantener el modelo como banco privado. D3 deberá conservar los vectores binarios y límites al trasladarlos a C++ y demostrar control de IOCTL concurrentes, tratamiento de falta de memoria, seguridad de memoria, paquetes WaveRT y retirada PnP. D4 deberá sustituir las identidades simuladas por autenticación Windows acreditada y probar la frontera real entre procesos. La ejecución de un controlador con Secure Boot/HVCI, WDK y firma sigue condicionada por D1. Coste incremental D2 de 0 €.

## Decisión y alcance

Adoptar un miniport propio **PortCls + WaveRT** con dos extremos independientes. La aplicación entrega únicamente PCM posprocesado mediante un canal privado autenticado. La captura lo publica como micrófono estándar. El render virtual consume y descarta audio para comprobar reloj, identificación y aislamiento en laboratorio. **Nunca conecta la mezcla pública a la captura.** Un cable compartido permitiría que cualquier reproductor inyectara señal, incluso con un solo pin abierto por el motor de Windows.

Esta decisión sacrifica la función de cable genérico. Reenviar el render exigiría autorización e identidad del productor demostrables. El servicio intermediario propuesto y la creación del dispositivo PnP requieren aprobación posterior. El siguiente paso independiente es un modelo en memoria.

| Alternativa | Evaluación |
|---|---|
| [SysVAD](https://github.com/microsoft/Windows-driver-samples/tree/main/audio/sysvad) · WDM/PortCls/WaveRT | Referencia principal para miniports, paquetes y energía. Permite controlar la posición sin hardware. Coste de C++ en kernel, sincronización y firma. Comparar el recorte con [SimpleAudioSample](https://github.com/microsoft/Windows-driver-samples/tree/main/audio/simpleaudiosample), que ya reduce la topología a altavoz y matriz de micrófonos. |
| [ACX sobre KMDF](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/acx-audio-class-extensions-overview) | Alternativa sólida para Windows 11. Circuitos y colas WDF facilitan la gestión de objetos. Cambia el modelo de SysVAD y exige revalidar el flujo. Reconsiderar si el control WDM independiente falla la revisión de seguridad o aislamiento. |
| AVStream/KS directo | Mayor responsabilidad sobre filtros, pines, estados y temporización sin ventaja demostrada para dos extremos PCM. |
| WASAPI, APO o aplicación en modo usuario | Conservan el DSP fuera del kernel. Por sí solos no crean este par MMDevice seleccionable. El [cable externo RC8C](VIRTUAL_MICROPHONE.md) sigue siendo una ruta separada con restricciones de identidad y licencia. |

### Qué aprovechar de SysVAD

Se revisó la rama `main`. El [cambio a C++17](https://github.com/microsoft/Windows-driver-samples/commit/1fd430c78971c31b624b0773bbea825d8b480d55) es una referencia histórica reproducible. Antes de importar cualquier fragmento, fijar revisión completa, archivos, hashes, avisos y diferencias frente a la versión revisada.

- [adapter.cpp](https://github.com/microsoft/Windows-driver-samples/blob/main/audio/sysvad/adapter.cpp) inicializa PortCls y usa KMDF sin sustituir el despacho. [minipairs.h](https://github.com/microsoft/Windows-driver-samples/blob/main/audio/sysvad/TabletAudioSample/minipairs.h) agrupa Wave y topología por extremo. Conservar ese patrón con dos pares y GUID propios.
- [minwavertstream.cpp](https://github.com/microsoft/Windows-driver-samples/blob/main/audio/sysvad/EndpointsCommon/minwavertstream.cpp#L1388-L1439) genera seno en `WriteBytes` y puede guardar render con `m_SaveData.WriteData` en `ReadBytes`. Sustituir ambos caminos íntegramente. Excluir archivos de audio, tonos, APO, palabras clave, Bluetooth, telefonía, offload, mezclador, procesamiento protegido y controles ficticios. El ejemplo no acredita un cable funcional, privacidad ni compatibilidad HVCI.

## Integración en la base real

```text
Usuario   fuente sintética → MicrophoneSignal → F13 opcional → cadena con F12
          → IProcessedAudioSink → VirtualMicrophoneBuffer → salida privada
          → IPC local → servicio restringido → IOCTL de escritura
Kernel    → cola PCM acotada → WaveRT captura → motor Windows → clientes de Windows
          WaveRT render ← motor Windows ← otros clientes  [descarte independiente]
```

- [MicrophoneEngine](../AudioControl.Audio/MicrophoneEngine.cs) elige `synthetic!`, desactiva la referencia de reproducción y marca simulación siempre que hay salida virtual. [Core](../AudioControl.Core/VirtualMicrophone.cs) solo ofrece `StartSimulation()`. Separar en el futuro origen, transporte y estado de validación. Identificar un ensayo con controlador y fuente sintética como tal. Mantener captura local y simulación sin cambios.
- Conservar [IVirtualMicrophoneTransport](../AudioControl.Audio/VirtualMicrophoneTransport.cs) con `Reserve/Open` y salida `Start/CheckEndpoint/WritableFrames/ReadClock/Write/Dispose`. El adaptador propuesto traduce créditos y posición a este contrato. Nunca abre el render público. Mantener vacía [ApprovedVariants](../AudioControl.Audio/VirtualCablePolicy.cs) y una política propia independiente. Sin autoactivación, cambio de predeterminados ni reintento por otro backend.
- [VirtualMicrophoneSession](../AudioControl.Audio/VirtualMicrophoneSession.cs) ya comprueba cancelación, época y edad al escribir. Hoy `canCommit` es un delegado local. Para cruzar procesos habrá que transmitir explícitamente generación, secuencia y vencimiento, y volver a comprobarlos al publicar. Un booleano previo no revoca bytes enviados.
- [F13](MICROPHONE_ECHO.md), [F12](VOICE_ISOLATION_RESEARCH.md), sus respaldos, ganancia, limitación, mezcla de canales, cuantización y remuestreo permanecen en usuario. Una caída de transporte corta el envío. El respaldo DSP puede dejar voz sin filtrar y debe advertirse. Antes de autorizar voz, fijar la referencia de [EchoPlayback](../AudioControl.Audio/EchoPlayback.cs) por ID independiente, bloqueando el seguimiento del predeterminado. En D1 solo señales sintéticas, incluida la referencia.

## Contrato de los extremos

Un adaptador software PnP raíz de instancia única, clase MEDIA, INF declarativo amd64, nombres e identificadores propios y estables. Una topología y un filtro WaveRT por flujo, unidos por pines puente internos a su extremo. Sin conexión física KS entre ambos. Proponer un pin de streaming de sistema por flujo y una instancia activa por pin. Windows gestiona los clientes compartidos. No prometer exclusividad del receptor ni compatibilidad con modo exclusivo.

| Extremo propuesto | Pin y formato v1 | En ausencia de productor |
|---|---|---|
| AudioControl Virtual Microphone | Categoría micrófono, captura KS OUT. PCM16 LE, 48.000 Hz, mono, máscara FC, 2 B/trama, 96.000 B/s. | Tiempo y eventos normales, ceros exactos. |
| AudioControl Virtual Render | Categoría altavoz, render KS IN. PCM16 LE, 48.000 Hz, estéreo FL/FR, 4 B/trama, 192.000 B/s. | Avanzar posición y confirmar consumo sin conservar ni exportar muestras. |

Validar `WAVEFORMATEXTENSIBLE`, subtipo, bits válidos, alineación, máscara y multiplicaciones antes de asignar. Publicar solo rangos, modos y periodos implementados. Admitir conversiones del motor compartido fuera del miniport. Probar negociación real del motor antes de fijar la matriz. Si exige otro formato o controles, revisar el contrato antes de ampliar superficie.

Aplicar [NeverSetAsDefaultEndpoint con Association](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/pkey-audiodevice-neversetasdefaultendpoint) por extremo. Validar de todos modos consola, multimedia y comunicaciones en ambos flujos. Si Windows elige alguno, bloquear el ensayo y registrar el fallo, sin restaurar roles automáticamente. Correlacionar IDs opacos, instancia PnP, contenedor, referencias de interfaz y pin, versión, catálogo, binario y ABI aprobados. Rechazar hermanos inesperados incluso inactivos, duplicados, datos parciales, inversión o reinstalación. Un nombre, GUID declarado por el dispositivo o firma del INF aislados son insuficientes.

## Confianza, consentimiento y protocolo propuesto

**Amenazas cubiertas por el diseño.** Otros reproductores, procesos ordinarios sin autorización, otra sesión, cliente falso, mensajes repetidos, abandono del productor y carreras. Confiar en Windows y los binarios e identidades aprobados. Un administrador hostil, una aplicación ya comprometida o un receptor que graba quedan fuera. Todo cliente al que Windows permita leer ese micrófono podría recibir la señal. Avisarlo antes de armar. Si se exige secreto por receptor, detener esta vía.

1. **Intento manual único.** Reservar captura, salida, duplicación y cambios de rutas en orden fijo. Antes de abrir, suscribir [MMDevice](../AudioControl.Audio/WindowsEndpointNotifications.cs), energía y sesión. Validar fuera del bucle de audio. Ligar confirmación a usuario y sesión activa, origen, par, referencia, huella y generación. Toda notificación MMDevice revoca de forma irreversible. Revalidar cada 250 ms, con evidencia válida menos de 500 ms. Vetar loopback, mezcla estéreo, fuente del mismo grupo, duplicación, referencia ambigua y permisos denegados. Ni perfil, ni arranque, ni reconexión otorgan permiso.
2. **Aplicación → intermediario.** Servicio local bajo cuenta de privilegios mínimos con [SID de servicio restringido](https://learn.microsoft.com/en-us/windows/win32/api/winsvc/ns-winsvc-service_sid_info), sin funciones de captura, red o almacenamiento de PCM. [Tubería local](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-createnamedpipea) de primera instancia, clientes remotos rechazados, DACL explícita para la sesión y servicio. Autenticar ambos extremos antes de enviar PCM. Verificar token, sesión y proceso vivo ligado a binario aprobado en ubicación sin escritura de usuario, identidad del editor y arranque autorizado. No fiarse del PID, nombre de ruta, SID de usuario o secreto persistido. Mantener la referencia al proceso y comprobar su salida. Si no se acredita la identidad del cliente o servidor, denegar. El WPF de desarrollo actual no acredita por sí solo esta frontera.
3. **Intermediario → controlador.** Un objeto de control WDM privado por adaptador mediante [IoCreateDeviceSecure](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdmsec/nf-wdmsec-wdmlibiocreatedevicesecure), GUID de clase exclusivo, `FILE_DEVICE_SECURE_OPEN`, DACL cerrada y comprobación del SID específico al abrir. Validar que la ACL admite esa identidad con el subconjunto SDDL disponible. Sin acceso genérico a usuarios ni derechos de administrador para la aplicación. Un único `FILE_OBJECT` productor, handle no heredable, identidad verificada por operación. Separar por objeto antes de despachar. Las IRP de audio siguen [PcDispatchIrp](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/portcls/nf-portcls-pcdispatchirp). Los [miniports KMDF](https://learn.microsoft.com/en-us/windows-hardware/drivers/wdf/creating-kmdf-miniport-drivers) no admiten objetos de control del framework. Probar viabilidad WDM y retiro PnP antes de aceptar este diseño.
4. **Contrato binario v1.** [IOCTL privados](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/defining-i-o-control-codes), `METHOD_BUFFERED`, acceso explícito de lectura para estado y escritura para mutaciones. `QUERY` devuelve versión, instancia, estado RUN, generación, créditos, posición, QPC y contadores. `ARM` crea una generación vinculada a la apertura y a un intento fresco. `SUBMIT` aporta PCM o silencio. `REVOKE` es idempotente y prioritario. Sin lectura de PCM, punteros, mapeos privados, offsets elegidos por cliente ni IOCTL genéricos.
5. **Validación.** Enteros LE de tamaño fijo. Definir offsets y vectores idénticos C#/C++. Cabecera propuesta de 48 B con versión y tamaño (2+2), flags (4), generación (8), secuencia (8), admisión y límite QPC (8+8), tramas y bytes (4+4). De 1 a 480 tramas. Silencio sin carga útil. Máximo 1.008 B. Comprobar tamaños exactos y aritmética antes de copiar. Rechazar campos reservados, secuencias repetidas o con salto, tiempo futuro, formato inesperado o generación ajena. La generación distingue intentos, nunca autentica. Inicializar cada byte devuelto y limitar `Information`. Seguir la [lista de seguridad del WDK](https://learn.microsoft.com/en-us/windows-hardware/drivers/driversecurity/driver-security-checklist).

## Memoria, reloj y revocación

Límites propuestos para la primera prueba. Los tamaños son de carga útil lógica. Medir aparte páginas, MDL, metadatos, pilas, copias del sistema e IPC.

| Propietario | Límite y comportamiento |
|---|---|
| Aplicación | [Cola RC8C](../AudioControl.Audio/VirtualMicrophoneBuffer.cs) de 100 ms, objetivo 45 ms. A 48 kHz mono, 4.800 tramas, hasta 19.200 B internos en float y 38.400 B de marcas. Un productor sin espera. La contención invalida continuidad. |
| IPC y servicio | Un mensaje de audio en vuelo, confirmación por secuencia y límite de tiempo. Preasignar un bloque por lado. Sin lista de reintentos, volcado o cola adicional del servicio. |
| Adaptador | Dos ranuras no paginadas NX de 480 tramas mono, 1.920 B de PCM en total. Objetivo de una ranura, máximo 20 ms. Reservar por crédito, impedir sobreescritura. Una ranura parcial ocupa su crédito hasta agotarse. |
| WaveRT | Un búfer cíclico por flujo. Objetivo de dos periodos de 10 ms. Techo propuesto de 40 ms por flujo, 3.840 B de captura y 7.680 B de render antes de redondear a páginas. Negociar con PortCls o rechazar limpiamente. Poner a cero también el relleno accesible. |

**Reloj.** La captura virtual en RUN manda. Desde una época QPC y su frecuencia calcular tramas absolutas a 48 kHz por cociente y resto con aritmética comprobada. El temporizador despierta, nunca determina cuánto avanzó. Posición lineal interna de 64 bits, offset circular alineado, contador de paquetes según el ABI y QPC de la primera muestra. [GetReadPacket](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/portcls/nf-portcls-iminiportwavertinputstream-getreadpacket) usa tamaño de búfer dividido por número de notificaciones. Señalizar solo paquetes completos. Mantener posición propia del render. PAUSE congela el avance y STOP reinicia contadores. Limitar recuperaciones tardías al búfer disponible, contar saltos, purgar lo viejo y rellenar huecos con cero.

**Adaptación.** Convertir QPC a la base de 100 ns de RC8C una sola vez. `ReadClock` publica tramas consumidas, 48.000 y marca coherente. `WritableFrames` ofrece crédito fresco de hasta 480 por escritura, descontando reservas. Separar ocupación real de créditos si hay bloques parciales. Sin captura RUN, no admitir PCM ni acumular voz para el siguiente cliente. Exigir receptor abierto antes de armar y cancelar al salir de RUN. La existencia de un pin RUN no identifica al receptor.

Reutilizar [DuplicationDriftController](../AudioControl.Audio/DuplicationDriftController.cs) y estimadores de RC8C. Corrección solo en usuario cada 250 ms, máximo ±1.250 ppm y pendiente 200 ppm/s. Con reloj de fuente dudoso usar ocupación. Si falla el reloj de publicación o retrocede, revocar. La edad máxima propuesta de 100 ms se cuenta desde la admisión pos-DSP de la trama más antigua hasta copiar al paquete WaveRT. Propagar ese vencimiento sin renovarlo en IPC. La cola, el periodo y el receptor se miden por separado. Los 109 ms de F12/F13 y p95 de cola de 47,2 ms del [cierre RC8C](VIRTUAL_MICROPHONE.md) proceden de ensayos sintéticos distintos. No son resultados del controlador ni una predicción extremo a extremo.

**Concurrencia y fallos.**

- Preparar recursos en PASSIVE_LEVEL. Un productor por apertura y consumidor DPC por flujo. Usar ranuras con estados libre, reservada, publicada y en lectura. Copiar fuera del bloqueo de índices, publicar con orden de memoria y comprobar época otra vez. En DPC solo memoria residente, trabajo acotado y sincronización breve. Sin asignaciones, esperas, archivos, llamadas de usuario ni DSP. Proteger referencias a eventos y paquetes frente a baja concurrente.
- En cada periodo inicializar a silencio. Antes de hacer visible el paquete, serializar con la revocación la comprobación final de generación, RUN, vigencia y secuencia. Desechar una copia invalidada. El vencimiento efectivo es el menor entre el plazo del bloque, la autorización de ruta y un arrendamiento local de 50 ms desde la última entrega válida, incluido silencio explícito. Nunca renovar un intento vencido. Sin datos, emitir ceros desde el primer déficit. Un fallo de protocolo del propietario revoca. Un extraño rechazado no debe alterar la sesión legítima.
- Parada, bloqueo, pérdida de IPC, muerte del proceso, `IRP_MJ_CLEANUP`, retirada sorpresa, salida de D0, cambio de ruta o suspensión invalidan el intento. Cerrar admisión primero, invalidar generación, cancelar IPC y purgar sin drenar voz. La aplicación solicita revocación inmediata sin esperar al próximo envío. Si no llega, el kernel comprueba caducidad antes de cada publicación. La garantía comienza al observar la revocación en cada frontera. Un paquete ya publicado o leído no se puede recuperar.
- Al detener el stream o retirar el adaptador, impedir nuevos callbacks, cancelar temporizadores, sincronizar DPC y esperar referencias activas a nivel pasivo antes de borrar, desmapear y liberar cada recurso una vez. No reutilizar ranuras con lectores antiguos. Completar IRP exactamente una vez, retirar enlace y objeto de control, balancear referencias PortCls/WDF. Si solo termina el productor y el pin sigue RUN, mantener el reloj con ceros. En usuario conservar `ReleasePending` y exclusión hasta finalizar trabajadores, F12/F13 y COM. Reanudación siempre desarmada.

## Herramientas, dependencias y licencias

**Matriz fijada para comprobar en laboratorio.** Elegir la fila [25H2 para VS 2022](https://learn.microsoft.com/en-us/windows-hardware/drivers/other-wdk-downloads) por reutilización. Objetivo inicial Windows 11 25H2 x64. La [rama más reciente](https://learn.microsoft.com/en-us/windows-hardware/drivers/download-the-wdk) 28000.3231 usa VS 2026. No mezclar builds de kits.

| Componente | Versión o condición de uso |
|---|---|
| Compilador | VS Community 2022 17.14.37930.15, MSBuild 17, carga C++ de escritorio, MSVC v143 14.44.35207, `cl.exe` x64 19.44.35230.0, C++17, bibliotecas x64 con mitigación Spectre, integración WDK. Proyecto Release x64 `WindowsKernelModeDriver10.0`, sin CLR, RTTI ni excepciones en kernel. Son versiones elegidas, no mínimos universales. |
| SDK + WDK | Fijar [SDK C++](https://www.nuget.org/packages/Microsoft.Windows.SDK.CPP/10.0.26100.6584), [SDK x64](https://www.nuget.org/packages/Microsoft.Windows.SDK.CPP.x64/10.0.26100.6584) y [WDK x64](https://www.nuget.org/packages/Microsoft.Windows.WDK.x64/10.0.26100.6584) **10.0.26100.6584** como referencia de versión. `WindowsTargetPlatformVersion=10.0.26100.0`. La revisión de mantenimiento no se deduce de la carpeta. Preferir instaladores oficiales con licencia final verificada. Sin incorporar paquetes al proyecto. |
| Controlador y validación | [Proyecto de referencia](https://github.com/microsoft/Windows-driver-samples/blob/main/audio/sysvad/TabletAudioSample/TabletAudioSample.vcxproj) con PortCls, stdunk, libcntpr y KMDF. Revisar imports reales, añadir Wdmsec para el objeto seguro. PortCls y WDF del sistema. Inventariar INF, SYS, CAT, PDB privado, hashes y herramientas StampInf, InfVerif, Inf2Cat, SignTool, análisis de controladores, WinDbg y HLK de la versión objetivo. |
| Situación local comprobada | VS, MSVC y `Windows.h` presentes. En rutas estándar 26100 y 28000 faltan `km/portcls.h`, `km/x64/portcls.lib` e `InfVerif.exe`. No se encontró `lib/spectre/x64` en ese MSVC. No hay compilación de driver acreditada. |
| SysVAD y SimpleAudioSample | El [repositorio se rige por MS-PL](https://github.com/microsoft/Windows-driver-samples/blob/main/LICENSE). Permite derivados y explotación comercial. Conservar avisos de copyright, patentes, marcas y atribución. Todo código cubierto que se distribuya como fuente exige MS-PL y texto completo. Binarios bajo condiciones compatibles. No exige publicar las fuentes por distribuir solo binarios. Sin derechos de marca, con alcance y terminación de patentes según el contrato. Separar la obra propia y registrar procedencia por archivo. |
| Ejemplo completo | El [README](https://github.com/microsoft/Windows-driver-samples/blob/main/audio/sysvad/README.md) enumera v142, ATL, Spectre y el submódulo [WIL bajo MIT](https://github.com/microsoft/wil/blob/master/LICENSE). No compilar la solución entera ni asumir que sus APO son dependencias del miniport. Si se usa WIL, fijar revisión y adjuntar avisos. Validar el recorte sin ATL, MFC ni WIL. |
| Herramientas Microsoft | [Community](https://visualstudio.microsoft.com/vs/community/) admite aplicaciones propias de pago para particulares y hasta cinco usuarios en organizaciones no empresariales, con condiciones. Confirmar elegibilidad. El SDK local, `Licenses/10.0.26100.0/sdk_license.rtf`, limita redistribución a componentes permitidos. La [licencia NuGet WDK 26100.6584](https://www.nuget.org/packages/Microsoft.Windows.WDK.x64/10.0.26100.6584/License) aparece como **pre-release**, con restricciones de entorno y vigencia. No asumir autorización comercial de ese paquete. Verificar el contrato exacto del medio elegido antes de usarlo. No redistribuir kits. |
| Aplicación | .NET 10/WPF y [NAudio.Wasapi + Core 2.2.1](../AudioControl.Audio/packages.lock.json) con [avisos MIT](https://github.com/naudio/NAudio/blob/v2.2.1/license.txt). Mantener aparte [DeepFilterNet y pesos](VOICE_ISOLATION_RESEARCH.md) y [WebRTC/AEC3 y transitivas](MICROPHONE_ECHO.md), con hashes, avisos y revisión del runtime. Nada de ello va en el SYS. Sin VB-CABLE, modelos ni grabaciones en el paquete del driver. |

## Secure Boot, HVCI y coste de distribución

- **Carga.** Mantener Secure Boot, VBS e integridad de memoria activos. Exigir [firma aceptada por Windows](https://learn.microsoft.com/en-us/windows/security/operating-system-security/driver-security/kernel-mode-code-signing-and-integrity) y política local. Un EV del editor por sí solo no habilita la carga. [HVCI](https://learn.microsoft.com/en-us/windows-hardware/drivers/driversecurity/implement-hvci-compatible-code) exige datos NX, pool no paginado no ejecutable, mapeos MDL sin ejecución, secciones alineadas a 0x1000, IAT en datos y ninguna página escribible y ejecutable. Prohibir código dinámico o automodificable. Revisar PE e imports, Driver Verifier con comprobación de integridad, ejecución bajo HVCI y prueba HLK de integridad. Compatibilidad pendiente de demostración.
- **Coste comprobable.** Investigación 0 €. [Registro](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/register-for-the-hardware-program) con organización verificada y Entra ID. Para enviar por atestación o WHCP, [Partner Center exige EV asociado y vigente](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/code-signing-reqs). SHA-256 y custodia de clave. [SSL.com](https://www.ssl.com/products/software-integrity/code-signing/ev/) anuncia 349 USD por un año como referencia, más custodia compatible, impuestos y renovación según contrato. Sin compra ni constancia de EV existente.
- **Ensayo.** [Microsoft distingue tres vías](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings). Atestación para pruebas de escritorio, sin certificación ni Windows Update minorista. Preproducción admite Secure Boot en dispositivos expresamente aprovisionados, fuera del permiso actual. Para laboratorio exigir imagen ya autorizada y paquete Microsoft aceptado. Sin ello, parar antes de cargar. No usar firma de prueba local, excepciones de arranque ni relajación de políticas.
- **Comercial.** Planificar [WHCP](https://learn.microsoft.com/en-us/windows-hardware/design/compatibility/whcp-certification-process), [HLK](https://learn.microsoft.com/en-us/windows-hardware/test/hlk/) y lista de pruebas vigentes para cada objetivo, paquete de resultados y firma devuelta por Microsoft. Aclarar con el programa la categoría del adaptador virtual y pruebas aplicables. Los [requisitos genéricos de audio](https://learn.microsoft.com/en-us/windows-hardware/test/hlk/testref/audio-device-testing-prerequisites) contemplan dos equipos y, según prueba, dispositivos, cableado o analizador. VHLK virtualiza el controlador de pruebas. No acredita por sí mismo al invitado como dispositivo certificable. Sin tarifa total verificada para certificación, licencias de laboratorio, equipamiento, personal o repeticiones. No presupuestar cero. Publicación y envíos externos fuera de alcance.

## Plan de implementación para Sol High

```text
MODE: PLAN ONLY
BASE: 8d0eeb4
GOAL: Prove a single authenticated post-DSP producer and silent failure with deterministic fakes.
LIMIT: Separate authorization per stage. No live audio, driver loading, installs, spending or security changes.
EXIT: Pass D2 before native work. Stop before VM execution without a trusted package and explicit approval.
```

Nombres orientativos de archivos futuros. Los criterios son objetivos de aceptación pendientes.

| Etapa | Entrega y criterio para avanzar |
|---|---|
| D2 · Modelo sin WDK | En `AudioControl.Tests/VirtualDriverModelTests.cs` y `VirtualDriverProtocolTests.cs`, reloj virtual, receptor, intermediario y transporte falsos. Contrato byte a byte, límites, falsos clientes, carreras y deriva según las pruebas inferiores. Conservar A–F de RC8C, F12/F13 sintéticos y suite Release. Sin exponer comandos de voz. |
| D3 · Compilación aislada | Tras aprobar herramientas y licencias, proyecto separado `drivers/AudioControlVirtual/{Adapter,Endpoints,WaveRtStream,Control,PacketRing}.cpp`, `Protocol.h`, INF y proyecto x64. Primero dos extremos silenciosos, después IOCTL. [Aislamiento del paquete](https://learn.microsoft.com/en-us/windows-hardware/drivers/develop/driver-isolation) con DIRID 13, sin coinstaladores. Compilación limpia, ABI comprobada, análisis estático, InfVerif /h, catálogo, revisión de imports, PE y avisos. Sin carga. |
| D4 · Usuario y confianza | Tras aprobar el servicio, `AudioControl.VirtualBroker`, `AudioControl.Audio/DriverVirtualMicrophoneTransport.cs` y `DriverRoutePolicy.cs`. Probar identidad mutua, revocación, cierre y limpieza con dispositivo falso. Revisión independiente del límite de privilegios. Si falla el objeto WDM o la ACL, bloquear y reconsiderar ACX. |
| D5 · VM autorizada | Solo con firma y autorización específicas. Comprobar primero silencio, luego marcador sintético y coexistencia F12/F13. Registrar versiones, trazas agregadas, límites y reversión. Una prueba de VM no autoriza voz ni publicación. |
| D6 · Decisión posterior | Resolver costes, derechos de distribución, categoría HLK, actualización y desinstalación. Requerir autorización separada para cualquier prueba física, instalación fuera del laboratorio o comercialización. |

### Estrategia de VM y criterios medibles

Usar en el futuro un invitado desechable y licenciado, [Hyper-V generación 2](https://learn.microsoft.com/en-us/windows/security/hardware-security/enable-virtualization-based-protection-of-code-integrity), Windows 11 x64 25H2 actualizado, vTPM, Secure Boot y HVCI **en ejecución**. Confirmar estado antes y después. Si el entorno no existe, detenerse. Consola básica, sin sesión mejorada, audio redirigido, USB, dispositivos del anfitrión, carpetas compartidas, portapapeles, credenciales reales ni red externa. Imagen limpia y punto de retorno en frío. Introducir únicamente paquete y banco verificados por hash. Para HLK futuro, controlador separado en red privada autorizada. Conservar solo métricas y eventos depurados. Revertir el invitado tras cada campaña, incluidos fallos de arranque.

1. **Identidad y silencio.** Exactamente 1+1 extremos con los formatos previstos. Comparar roles antes y después. Receptor sintético compartido sin permiso de envío, productor ausente, segundo productor, reinicio y retorno de suspensión deben dar cero muestras de voz. Escribir un marcador B solo al render y verificar ausencia de B en captura aun con marcador A simultáneo por IPC. Verificar A exacto en el modelo, correlación y conversión del motor por separado en VM.
2. **Protocolo.** Rechazar sin publicar los mensajes truncados, sobredimensionados, repetidos, desordenados, vencidos o de otra generación. Probar handle duplicado, mismo usuario desde otro proceso, otra sesión, servicio impostor y cierre durante copia. Cero lecturas de PCM por IOCTL, accesos fuera de rango o ampliaciones de privilegios.
3. **Reloj.** En modelo, 120 s por caso a 0 y ±500 ppm. Tras cebado, sin déficit ni descartes en régimen nominal, cola de usuario entre 10 y 90 ms, máximo dos ranuras privadas y ninguna trama publicada con edad ≥100 ms. Inyectar ±2.000 ppm, wrap de contador, QPC erróneo, DPC tardío y saturación. Exigir límites, contadores y silencio deterministas. Medir p50/p95/p99 por bloque, CPU, memoria privada, pool, tiempos DPC, pérdidas y latencia por correlación separando DSP, IPC y receptor.
4. **Ciclo de vida.** Intercalar 1.000 arranques y paradas en el modelo y al menos 100 en VM. Terminar aplicación y servicio por separado, retirar el dispositivo, cancelar durante apertura y publicación, simular D0/D3 y fallo de asignación. Cero publicaciones nuevas tras revocación observada o vencimiento. Sin reanudación automática, fugas de referencias, timers, handles, IRP ni crecimiento sostenido de pool. Verificar actualización, desinstalación y reversión sin restos ni cambios de roles.
5. **Seguridad de plataforma.** En una campaña autorizada independiente, Driver Verifier limitado al controlador en el invitado, integridad de código, pool especial, IRQL, bloqueos y estrés. Cero infracciones, bloqueos o fallos de kernel. Separar rendimiento sin instrumentación. El resultado HLK oficial se documentará aparte.

**Riesgos prioritarios.** P0 por inyección o fuga de voz, uso de memoria liberada en DPC y caída del sistema. Impiden cargar si fallan aislamiento, revocación o retirada segura. P1 por firma, licencias, elegibilidad HLK, roles predeterminados y negociación de periodos. Impiden distribuir hasta aportar evidencia. P2 por latencia y coste del intermediario. Medir antes de optimizar. **Siguiente decisión para Sol High** — autorizar únicamente D2 con señales sintéticas y sin herramientas nuevas.
