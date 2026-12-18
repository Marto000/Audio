# RC8C-D4 · Controlador virtual experimental

**18/12/2026 · base `dcff5cd0bc93f7193f838b1794c764e1819e186d` y D3 preparado · Windows 11 x64.** Compilación y simulación verificadas. Validación en ejecución del controlador pendiente de una VM autorizada y paquete con firma aceptada.

## Diseño

El adaptador WDM `Root\AudioControlVirtual` usa PortCls con cuatro filtros y dos extremos independientes, **AudioControl Virtual Microphone** (PCM16 mono FC, 48 kHz) y **AudioControl Virtual Render** (PCM16 estéreo FL/FR, 48 kHz). Una instancia de streaming por flujo, topología y WaveRT conectados exclusivamente dentro de cada flujo. El INF asigna referencias, identificadores y nombres propios. El código define GUID de producto, fabricante, pines y clase privada. Aplica NeverSetAsDefaultEndpoint para los tres roles/dos flujos. El registro efectivo en MMDevice, los nombres y los roles requieren prueba en VM.

- `Adapter.cpp` delega las IRP de audio en PortCls, crea el objeto de control separado al añadir el único adaptador, registra la interfaz de energía, detiene ambos relojes y revoca durante retirada, suspensión y consultas PnP. En retirada sorpresa elimina el enlace y marca el objeto de control para borrado. Las aperturas supervivientes conservan su ruta de limpieza. La admisión tras reanudación exige nueva apertura/ARM. Una segunda instancia se rechaza durante la vida del controlador.
- `Endpoints.cpp` describe dos rutas PCM fijas, ADC/DAC virtuales y la propiedad de identificador. Negociación, tamaño y formato se limitan a lo implementado. Rollback de subdispositivos y conexión registrados si falla el arranque.
- `WaveRtStream.cpp` reserva páginas mediante PortCls y mapa kernel NX. Notificación de uno o dos paquetes de 10 ms y búfer de hasta cuatro periodos en modo sin notificaciones. El tamaño solicitado se rechaza si supera la capacidad, y se redondea al periodo admitido. Memoria útil máxima 3.840 B de captura y 7.680 B de render (4.096/8.192 B redondeados). Inicialización de páginas completas, limpieza de PCM en parada y liberación, temporizador cancelado y DPC sincronizadas antes de destruir el stream. La posición avanza a paquetes completos desde reloj monotónico. El render únicamente confirma consumo sin acceder al PCM. El último paquete de captura se publica con tiempo QPC de la primera muestra. El retraso de periodos limpia la cola y la memoria circular. Sin asignaciones en DPC.
- `Control.cpp` separa las IRP privadas y valida acceso, longitudes, código, versión y secuencia antes de copiar. `Protocol.h` implementa la cola de dos ranuras PCM (1.920 B; estado completo 2.072 B) y se compila también en el banco de usuario. Todo estado y las copias acotadas se serializan con un spin lock. Si falta autorización, el productor caduca, se satura la cola o se pierde continuidad, se purga y se publica silencio. El reloj del flujo sigue avanzando en RUN disponible. Las muestras ya publicadas pueden haber sido leídas.
- `BrokerTransport.h` ofrece al intermediario futuro apertura no heredable y llamadas síncronas de tamaño fijo. Se usa solo desde una identidad autorizada, sin arranque automático ni conexión desde WPF. Sin peticiones de control pendientes ni colas de IRP privadas. Una cancelación observada antes del compromiso revoca. La limpieza de la apertura purga y libera referencias. Un fallo reduce a cero la información devuelta.

### Transporte y frontera de confianza

Objeto privado `\Device\AudioControlVirtualControl`, ruta Win32 `\\.\Global\AudioControlVirtualControl`. DACL inicial cerrada mediante IoCreateDeviceSecure y GUID de clase exclusivo. Antes de publicar se establece DACL protegida con una sola ACE de acceso de lectura/escritura para el SID de servicio **AudioControlVirtualBroker** (`S-1-5-80-4190362778-1606171268-808478466-3026236061-2705364386`, contrastado con `sc.exe showsid`). Cada operación exige solicitud de usuario en contexto del proceso solicitante, token primario de LocalService restringido, sesión 0, sin impersonación, y SeAccessCheck contra la misma ACL. Se comprueba identidad por FILE_OBJECT, EPROCESS y token referenciados. Los handles transferidos a otro proceso carecen de autorización de escritura. La limpieza libera referencias en cualquier contexto de proceso.

Contrato D2 conservado: cabecera LE de 48 B, PCM máximo 960 B, respuesta exacta 112 B. Códigos CTL_CODE de tipo privado 0xAC81 y METHOD_BUFFERED.

| Operación | IOCTL | Acceso |
|---|---|---|
| QUERY | 0xAC816000 | lectura |
| ARM | 0xAC81A004 | escritura |
| SUBMIT | 0xAC81A008 | escritura |
| REVOKE | 0xAC81A00C | escritura |
| REFRESH_ROUTE | 0xAC81A010 | escritura |

ARM representa la confirmación fresca del intermediario autenticado y exige captura RUN. Cada apertura permite un único intento. REFRESH_ROUTE es extensión nativa de v1 para renovar de forma explícita los 500 ms de ruta. Usa la cabecera de REVOKE con generación positiva y demás campos cero. La generación distingue intentos. SUBMIT conserva secuencia estricta, edad máxima 100 ms y arrendamiento local 50 ms. El tiempo absoluto del ABI se expresa en unidades de 100 ns de QueryInterruptTimePrecise/KeQueryInterruptTimePrecise, coherentes entre procesos. GetReadPacket devuelve QPC crudo según PortCls. El estado publica posición de paquetes completados en tramas y tiempo actual, cuya correlación y jitter deberán medirse. Un retroceso observado del reloj invalida la instancia de la cola.

La frontera implementada aísla el productor privado por servicio, proceso, apertura y generación. El servicio real y la autenticación mutua de aplicación/sesión de usuario de D1 aún requieren implementación y validación separada. Una captura MMDevice estándar puede ser leída por clientes a los que Windows otorgue permiso. La ACL de audio del INF es propia de los filtros públicos. El alcance experimental de D4 excluye la instalación o creación del servicio y la activación del micrófono. F12/F13 y el consentimiento de la aplicación permanecen en usuario.

El límite de memoria anterior cubre las reservas del miniport. La copia METHOD_BUFFERED del I/O Manager y las consultas de token son memoria de Windows. La DACL cierra el dispositivo a productores ajenos. El intermediario autorizado limita también su tamaño de envío a 1.008 B. Las APIs de seguridad, PortCls, MDL y energía están compiladas y verificadas estáticamente, pendientes de validación efectiva bajo Windows.

## Compilación y evidencia

Desde la raíz, en una sesión compatible con la ejecución local de scripts.

```powershell
.\drivers\AudioControlVirtual\compilar.ps1 -VerifyReproducibility -AddressSanitizer
```

El script fija VS 17.14, MSVC 14.44.35207, WDK 10.0.26100.6584 y SDK build 26100, exige análisis recomendado WDK y warnings como error, genera SYS y catálogo sin firma, ejecuta InfVerif /h y /w, Inf2Cat para 10_GE_X64, ApiValidator del build, inspección PE y pruebas offline. El output por defecto es `artifacts/rc8c-d4/final`.

| Evidencia | Resultado |
|---|---|
| Referencia D3 | EndpointsCommon y TabletAudioSample Release x64, 0 errores/avisos, logs 4,17/4,19 s. SysVAD y WIL fijados a los pins D3. TabletAudioSample.sys 238.592 B, SHA-256 `6282FA0988CD62EFBE0A7C830B2B14F6CAEA1DC558114E24F3070B0ACABCB793`. |
| D4 compilación | Dos reconstrucciones Release x64 con análisis recomendado, 0 errores/avisos, SYS idéntico de 38.400 B, SHA-256 `5BA4820F65DF46EF0631B9B67C71E58F0FF96211EA3747C9FDB11FE40916B5B7`. |
| D4 herramientas | InfVerif oficial ubicado en `Tools\10.0.26100.0\x64`, /h y /w válidos; Inf2Cat sin errores/avisos; ApiValidator Universal. PE x64 nativo, NX, secciones de 4 KiB, IAT en datos, sin W+X; CFG y cookie de seguridad. SYS y CAT NotSigned. |
| D4 banco nativo | 19.505 aserciones, vector binario D2, 10.000 mensajes inválidos, truncamientos, límites, créditos parciales, expiración, 1.000 ciclos, 300 carreras simuladas. Repetición con AddressSanitizer sin errores. Usa la cola real compilada para usuario y un mutex que modela el bloqueo del kernel. |
| Regresión gestionada | 718/718, 46 s, con F12/F13 sintético y MMDevice pasivo en copia aislada; NU1900 en restauración por ausencia de acceso a la fuente de vulnerabilidades de NuGet. |
| Tiempo y coste | Aproximadamente 12 s para reconstrucciones, herramientas y bancos nativos finales. 0 € adicionales. |

Evidencia principal: `final/{build,rebuild}.log`, binlogs, `infverif-{h,w}.log`, `inf2cat.log`, `pe.log`, `tests.log`, `asan.log`, `result.json` y `managed/managed.trx`. Artefactos sin firma en `final/package`, símbolos en `final/bin`. [Avisos de dependencias](NOTICES.md).

## Plan de validación en VM aislada (pendiente)

1. Autorizar campaña por separado con paquete firmado por Microsoft que acepte la VM. Invitado Windows 11 25H2 x64 licenciado, Hyper-V generación 2, Secure Boot, vTPM e integridad de memoria activos y comprobados según D3. Punto de retorno limpio, sin credenciales reales, redirección de audio, micrófono físico ni red externa.
2. Inventariar sólo el par nuevo, los IDs y propiedades. Comprobar roles de consola, multimedia y comunicaciones inalterados. Negociar PCM48 mono/estéreo, periodos, buffers y notificación/eventos compartidos. Verificar silencio exacto con productor ausente, y que un marcador en render jamás aparece en captura.
3. Preparar intermediario autorizado y sintético en LocalService con SID restringido. Probar apertura negativa por usuario común, administrador sin SID, otro servicio, otro proceso/sesión y handle duplicado. Probar token impersonado, identidad de servicio válida, dos productores, confirmación única, renovación y mensajes truncados/oversize/caducados/repetidos. Confirmar mismo ABI y dominio temporal.
4. Probar entrega del marcador sintético y contadores de posición/créditos, latencia, tasa de DPC, memoria residente y jitter. Ejecutar pérdida de productor, cancelación concurrente, cierre, pausa/STOP, suspensión, D0, parada PnP, retirada sorpresa y recuperación sin rearmado automático. Comprobar silencios tras revocación y ausencia de fuga de pool/MDL/handles/eventos. Incluir fallos inducidos de asignación y registro de subdispositivos. Acreditar recuperación de rebalanceo y descarte de paquetes tardíos.
5. Con autorización, Driver Verifier orientado a integridad de código, pool, IRQL, I/O y concurrencia dentro de la VM, además de pruebas HLK aplicables. Recoger trazas y minidumps privados, revertir a la instantánea. Requerir Secure Boot/HVCI activos durante toda la prueba. Sin carga autorizada, el cierre permanece experimental.

Referencias: [WaveRT](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/portcls/nn-portcls-iminiportwavertstreamnotification), [Verificación INF](https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/infverif), [SDDL de dispositivos](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/sddl-for-device-objects), [SeAccessCheck](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/nf-wdm-seaccesscheck), [HVCI](https://learn.microsoft.com/en-us/windows-hardware/drivers/driversecurity/implement-hvci-compatible-code), [D1-D3](../../docs/VIRTUAL_AUDIO_DRIVER.md).
