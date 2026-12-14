# AudioControl 1.0.0-rc.4 · consolidación del 14/12/2026

Base `e1d862b`, Windows 11 x64. Dos candidatas locales sin firma ni autorización de distribución. Coste adicional 0 €. [Inicio de cada ZIP](../README.md) · [Mediciones](PERFORMANCE.md) · [Protocolos ampliados e historial](RELEASE_VALIDATION.md).

## Incidencias y alcance

- **F01.** Las secciones ya conservaban listas iguales, pero al silenciar se deshabilitaba el botón enfocado hasta recibir respuesta. WPF podía transferir el foco y solicitar al ScrollViewer que mostrara el nuevo destino. La operación ahora rechaza la reentrada sin deshabilitarlo. El foco de ratón sobre un borde visible no fuerza desplazamiento. Se mantiene la navegación por teclado. Las notificaciones ordinarias actualizan tarjetas por ID y las altas y bajas conservan los contenedores de filas supervivientes. Prueba WPF con 12 salidas, foco lógico, identidad del botón y desplazamiento vertical. Falta repetir con Headset Earphone.
- **F02 y F03.** Los intervalos de 18 ms sustituyen la espera reiniciable de 120 ms. Dispositivos, grupos y sesiones escriben durante el gesto. Se conserva el último valor y se fijan las sesiones al capturar. La barra y el pulgar comparten el cálculo horizontal. También se aplica a la ganancia general y por destino de duplicación, que opera localmente. Soltar, Esc, cambio de contexto, pérdida de captura, desactivación de ventana y cierre terminan el gesto. Esc conserva el nivel alcanzado.
- **F05.** En Preferencias, la casilla de borrado y la confirmación final separan el restablecimiento de la eliminación de perfiles. Los perfiles retenidos incluyen sus atajos y efectos. Si hay escrituras pendientes se pide reintentar. Se relee el archivo, se comprueba la titularidad del inicio, se guarda por sustitución atómica y se cierra con la parada ordinaria de motores y sin guardar la posición anterior. Si falla el guardado se intenta reponer la entrada propia y se informa de un posible fallo de recuperación. Archivo ilegible o titularidad dudosa impiden el cambio. No se restablece el audio de Windows.
- **F04** queda fuera del alcance.

## Ediciones y comprobaciones

Extraer los ZIP de `artifacts/distribution` por separado y ejecutar desde cada carpeta en PowerShell. Verificar el SHA-256 antes de extraer y el manifiesto con `.\Instalar.ps1`. Cerrar la otra edición.

| Edición | Comando | ZIP en bytes | SHA-256 |
| --- | --- | ---: | --- |
| Convencional | `.\app\AudioControl.App.exe` | 60.533.567 | `0B1799850B3A305D748E9996B5280B356D00B5A5797CA858297673E10CE95768` |
| Validación | `.\app\AudioControl.App.exe --validate-experimental` | 60.639.394 | `1F5DCBB01674403E0D4428BD38E7461CCE76CCFEA2C02FDDA2497B5F9AEA698E` |

La convencional bloquea los argumentos de prueba y no contiene la sonda. La de validación añade cuatro archivos del auxiliar de rutas limitado a IPC. Guarda sus datos aparte y no ofrece inicio automático. La habilitación dura una ejecución. La tarjeta de validación distingue herramientas habilitadas de capturas en marcha. Básico permite operar las copias y el aislamiento disponibles. Profesional añade rutas, controles por sesión, sincronización y efectos. Desarrollador añade identificadores, métricas y diagnósticos.

- `scripts/validar.ps1` con restauración bloqueada en caché y NuGetAudit=false solo en el proceso. Release sin errores ni avisos, **574/574** pruebas, ninguna omitida, 51,6 s en total. Nueve casos adicionales sobre los 565 originales. Se reutiliza [A1](DEPENDENCIES.md) sin cambios de paquetes.
- Los dos ZIP pasaron comprobación del runtime, iconos, licencias, metadatos de versión, restricciones y manifiesto, instalación y actualización temporales, restauración inducida, rechazo de archivos ajenos y retirada. Adicionalmente se actualizó rc.3 convencional a rc.4, verificando el respaldo y la conservación de preferencias con perfil sintético. El auxiliar rechazó un mensaje nulo.
- Evidencias locales en `artifacts/phase10-*.log`. Las hojas de `artifacts/validation` están asociadas a los SHA-256. Se conservan las acreditaciones históricas de 1B–2C y las 269 comprobaciones positivas comunicadas en 3G. Ninguna comprobación física nueva de rc.4 se da por superada.

## Campaña física reducida · pendiente del propietario

Usar una cuenta de prueba, anotar los valores de partida, empezar con niveles bajos y restaurar al finalizar. Detener ante realimentación, volumen inesperado o pérdida de control. Registrar edición, revisión de Windows, resultado y recuperación, sin audio ni datos personales.

1. **Convencional en equipo limpio.** Comprobar arranque, bandeja, teclado, ambos idiomas y ausencia de herramientas experimentales incluso en Desarrollador. En Preferencias, cancelar primero y restablecer después con un perfil desechable. Reabrir y comprobar conservación y, en otra pasada, eliminación confirmada. Revisar inicio automático propio y audio de Windows intacto.
2. **Control directo.** Con la tarjeta de Headset Earphone junto al borde, silenciar y reactivar. Verificar foco y desplazamiento. Con señal segura, arrastrar en dispositivo, grupo y sesión fuera de la barra y soltar. Contrastar respuesta audible, último nivel y cambios externos. Probar Esc y cambio de ventana.
3. **Rutas y copias.** Comprobar arranque experimental sin argumentos y después con activación. En Profesional, solo para Chrome de escritorio acreditado en Windows 11 x64 26300.10248 y ABI verificada, consultar, aplicar y restaurar una ruta. En otros casos verificar el bloqueo. Probar copia de salida y de aplicación con destinos distintos, hasta cuatro si están disponibles. Verificar ganancia, retardo, deriva, rechazo de bucles, desconexión y parada. La sincronía acústica requiere instrumental.
4. **Micrófono local.** Solo en privado y tras inicio manual, comparar medidores de entrada y salida, paso alto, ganancia, puerta, reducción, compresor, limitador, ganancia automática y aislamiento adaptativo. Comprobar exclusiones, parada y ausencia de reinicio tras suspensión.

La regresión breve no acredita estabilidad prolongada, rendimiento en juegos ni calidad acústica. Mantener los protocolos C4 y D2–D6 antes de promocionar funciones. Siguen fuera de la candidata la escucha de micrófono, el transporte virtual y la separación neuronal. No instalar componentes ni forzar la compatibilidad.
