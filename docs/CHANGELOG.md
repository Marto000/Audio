# Historial de cambios

## 1.0.0-rc.4 · 14 de diciembre de 2026

- F01. El silencio conserva el foco, las filas y el desplazamiento durante las actualizaciones ordinarias.
- F02 y F03. Escritura durante el arrastre en dispositivos, grupos y sesiones. Captura horizontal también para los niveles de duplicación.
- F05. Restablecimiento confirmado con conservación predeterminada de perfiles y recuperación ante fallos de escritura.
- Paquete local de validación con activación explícita, datos independientes y auxiliar limitado al enrutamiento. El paquete convencional conserva las restricciones. [Resultados y límites](RC4.md).

## Bloque 5 · perfiles y escritorio

- Perfiles locales de volumen y silencio con roles predeterminados opcionales. Aplicación por perfil, atajo global o bandeja. Los dispositivos ausentes se omiten, los perfiles incompatibles se identifican y los fallos parciales se comunican por dispositivo.
- Acciones de mostrar y salir desde la bandeja e inicio automático por usuario, desactivado por defecto. Release y 417 pruebas superadas. Las pruebas nuevas usan simulaciones y datos temporales. Comprobación física aplazada.

## Cierre provisional del bloque 4

- Referencia administrada de cancelación de eco limitada a simulación, con alineación fraccionaria, adaptación, bypass y recuperación. La suite de cierre pasó 406 pruebas, 11 de ellas de 4E. [Prototipo 4E](MICROPHONE_ECHO.md)
- 4F y 4G se aplazan hasta una revisión estratégica. El único ensayo de salida virtual fue inconcluyente y se conserva como diagnóstico aislado. La salida virtual y el aislamiento de voz objetivo siguen sin integración. La validación física se reserva para la campaña final. [Decisiones 4F–4G](MICROPHONE_4F_4G_RESEARCH.md)

## Cierre provisional de 4A–4D

- Reducción de ruido estacionario, estimación de actividad y puerta, ganancia manual y automática, compresión y limitador por muestra. Visualización bilingüe de niveles de entrada y salida.
- Validación, auditoría y entrega reproducibles mediante scripts locales. Implementación experimental completada. El propietario confirmó 395 pruebas automatizadas superadas y aplazó la validación física a la campaña final. [Procesamiento](MICROPHONE_PROCESSING.md)

## Fase 4A · captura experimental de micrófono

- Sección Micrófono en español e inglés. Selección de una entrada, captura manual por WASAPI compartido con `--validate-microphone` y medición de señal local.
- Motor independiente con búfer acotado, exclusión entre instancias de una sesión y parada al suspender o cerrar. Investigación de procesamiento local, licencias y rutas de micrófono virtual.
- Pasaron 365 pruebas automatizadas. La auditoría externa de NuGet sigue no concluyente. Validación física del propietario pendiente. [Motor y protocolo](MICROPHONE_CAPTURE.md)

## Fase 3G · cierre provisional

- 3G: validación funcional realizada; cierre provisional con evidencias y pruebas prolongadas pendientes. El propietario comunicó 269 comprobaciones físicas positivas.
- G, J y M conservan validaciones parciales. N queda aplazado por decisión del propietario a la fase final del desarrollo. Los pendientes son requisitos de aceptación definitiva y lanzamiento comercial. [Registro de validación](BLOCK_3_VALIDATION.md#registro-del-cierre-provisional-de-3g)
- Restauración bloqueada y compilación Release correctas. Pasaron 326 pruebas automatizadas. La auditoría externa de NuGet quedó bloqueada por falta de acceso al origen de avisos.

## Fase 3F · cierre técnico

- Estados de funcionamiento parcial y detención pendiente, supervisión de progreso y recuperación manual tras liberar todos los recursos.
- Exclusión mantenida durante bloqueos y callbacks tardíos, invalidación de formato o servicio y parada tras suspensión, reanudación o cierre. Diagnósticos locales acotados y mensajes de recuperación en español e inglés.
- Restauración bloqueada y Release correctas, con 326 pruebas superadas. La resistencia simulada completó 400 ciclos con 124 fallos inyectados y cero fallos de reinicio. El contraste con la caché oficial de avisos de NuGet no detectó coincidencias en los seis proyectos. Los resultados físicos se recogen en el cierre de 3G. [Verificación de dependencias](DEPENDENCIES.md)

## Fase 3E

- Selector de aplicación y captura experimental del árbol de un PID verificado mediante Process Loopback. Reutiliza el reparto PCM a un máximo de cuatro destinos.
- Validación del proceso y de rutas originales conocidas, cancelación y plazo de espera, parada segura y validación física en 3G. Pasaron 306 pruebas. El propietario completó la auditoría externa de NuGet de 3E sin vulnerabilidades detectadas en los seis proyectos.

## Fase 3D

- Compensación por reloj y ocupación con PI y remuestreo adaptativo continuo. Tres perfiles de latencia, retardo manual por copia y métricas digitales en Sincronización.
- Simulaciones comparativas de 30 minutos, 2 horas y 8 horas virtuales. Pasaron 287 pruebas y NuGet no informó vulnerabilidades en los seis proyectos. El propietario confirmó las 18 comprobaciones físicas mínimas. Las pruebas prolongadas y la caracterización acústica instrumental quedan en 3G.

## Fase 3C

- Volumen y silencio digital general e individual, restauración de niveles seguros y lectura de la ganancia objetivo en Duplicación.
- Rampa independiente de 10 ms al renderizar cada copia y saturación de salida acotada. Pasaron 254 pruebas con los escenarios de audio simulados. NuGet no informó vulnerabilidades directas ni transitivas en los seis proyectos. Las comprobaciones físicas se agrupan en 3G.

## Fase 3B

- Una sola captura WASAPI compartida alimenta hasta cuatro destinos con conversión, búfer, métricas y trabajador de render independientes.
- Añadir y retirar destinos con el motor detenido, parada individual y aislamiento de fallos. El cierre pasó 231 pruebas. El propietario confirmó externamente que la auditoría de NuGet no detectó vulnerabilidades en los seis proyectos. Las pruebas físicas se agrupan en 3G.

## Fase 3A

- Pantalla experimental Duplicación y motor WASAPI compartido para una salida de origen y una secundaria. Captura deshabilitada en el arranque ordinario. El propietario confirmó seis comprobaciones físicas mínimas. La validación exhaustiva se trasladó a 3G.
- Conversión PCM nominal, ganancia fija del 10 %, cola acotada, métricas y parada segura. Las 216 pruebas pasaron y el ensayo de audio usó PCM sintético. La auditoría de NuGet terminó sin vulnerabilidades detectadas.

## Fase 2C.3

- Consolidación del selector, consulta de Win32 con identidad comprobada y habilitación ordinaria experimental de Chrome tras las 20 verificaciones físicas confirmadas por el propietario. La auditoría externa de NuGet no informó vulnerabilidades en los seis proyectos. La escritura de prueba sigue limitada a Chrome en la compilación validada. Desactivación local y salida oficial disponibles.
- Distinción de disponibilidad de endpoints y separación de preferencia persistente y salida observada. Pruebas simuladas de cambio de PID, reconexión y edición externa sin restauración automática.
- 176 pruebas superadas y dos observaciones comparativas de 30 minutos. Investigación preparatoria de duplicación mediante WASAPI, sin implementación ni captura de audio.

## Fase 2C.2

- Consultas desde Mezclador y selector experimental de salida de Chrome con validación de identidad, política anterior y destino. La escritura queda deshabilitada al arrancar normalmente.
- Auxiliar local acotado y aislado con Job Object, verificación por rol y diagnóstico diferenciado del flujo efectivo. Alternativa oficial desde Mezclador.
- Asignación y restauración cubiertas por simulación. 166 pruebas superadas. El propietario confirmó las 15 comprobaciones físicas, incluido el setter, la restauración de Chrome, la conservación de Communications, volumen y silencio y el cierre del auxiliar.

## Fase 2C.1

- Investigación de política de salida por aplicación, ABI, compatibilidad y distribución. Viabilidad parcial.
- Diagnóstico aislado de detección y consulta de solo lectura. En 26300.10248 x64 respondió el getter moderno para preferencias vacías. La alternativa oficial usa `ms-settings:apps-volume`.
- Modo detallado de consola con identidad del proceso reportado, motivos de exclusión y lectura por rol. Chrome conservó la salida tras reabrirse y la sesión del reproductor multimedia se clasificó como multiproceso sin consultar su política.
- El propietario confirmó la persistencia tras reiniciar, la restauración por rol desde Configuración y la independencia de Wallpaper Engine. La auditoría externa de NuGet no informó vulnerabilidades en los seis proyectos.
- 148 pruebas automatizadas superadas. Se verificaron seis cierres de AudioControl en modo de solo lectura sin reproducir el cierre lento.

## Fase 2B

- Control de volumen y silencio de sesiones individuales y grupos en Mezclador. Incluye detalle por sesión, alcance de filtros, estados mixtos, ajuste al 100 % y resultados parciales.
- Operaciones serializadas y verificadas mediante `ISimpleAudioVolume`, con reconciliación por revisión y pruebas de la carrera de silenciamiento.
- Pruebas automatizadas con sesiones simuladas, integración de solo lectura y validación física. El usuario confirmó satisfactoriamente las 19 pruebas físicas de 2B.
- Ampliada la evaluación de política de salida por aplicación para una decisión posterior.

## Fase 2A

- Mezclador de solo lectura con grupos de aplicaciones, detalles de sesión, iconos, búsqueda y filtros.
- Monitorización por eventos de sesiones de todas las salidas activas compatibles y medidores al mostrar Mezclador.
- Resolución local de identidad de procesos, estado mixto de grupos y pruebas de regresión.
- Investigación para un futuro control de sesiones y enrutamiento por aplicación.

- El usuario confirmó satisfactoriamente las 15 pruebas físicas de 2A.

## Fase 1C

- Selección de entrada y salida principales y de comunicaciones, roles individuales y cambio rápido de salida.
- Adaptador privado aislado con comprobación de capacidad, validación de endpoints activos y verificación pública de cada rol.
- Informe de resultados parciales y acceso a Configuración de sonido de Windows.
- Se conserva el control de volumen y silencio. El usuario confirmó las 13 pruebas físicas de 1C. La restauración bloqueada, Release y las 76 pruebas automatizadas se verificaron para el cierre.

## Fase 1B.1

- Corregida una carrera al silenciar y reactivar. Una instantánea entregada durante la escritura podía invalidar la lectura confirmada incluso si no cambiaba el estado de silencio. La tarjeta conservaba «Silenciar» y la siguiente pulsación podía repetir el estado que Windows ya tenía.
- La tarjeta sólo invalida esa lectura si observa un cambio de silencio. Cada pulsación alterna el estado leído del endpoint dentro de la operación serializada de Core Audio. El volumen permanece intacto.
- Las pruebas reproducen la etiqueta incorrecta antes de la corrección con las tarjetas WPF de entrada y salida. La regresión incluye estado inicial silenciado, ciclos consecutivos, cambios externos, denegación de acceso y desconexión. Las escrituras de prueba usan dispositivos simulados.
- El usuario confirmó satisfactoriamente las comprobaciones físicas pendientes de 1B y las ocho pruebas manuales de regresión de 1B.1. El cierre se verificó con restauración bloqueada, compilación Release y 56 pruebas automatizadas superadas.

## Fase 1B

- Control de volumen y silencio por dispositivo activo, con salida multimedia predeterminada destacada.
- Agrupación de cambios rápidos del deslizador, verificación previa de estado y reconciliación con cambios externos.
- Controles accesibles por teclado y pruebas con sesiones de audio simuladas y tarjetas WPF reales.
- Procedimiento manual de pruebas con hardware. Las comprobaciones automatizadas en Windows se mantienen en modo de solo lectura.

## Fase 1A

- Inventario de entrada y salida mediante Core Audio, con nombre, identificador, estado y roles predeterminados.
- Lectura de volumen y silencio de endpoints activos. Actualización por notificaciones y mediante botón.
- Interfaz bilingüe con dispositivos inactivos desplegables y mensajes de inventario vacío o lectura degradada.
- Pruebas con un origen simulado y comprobación de solo lectura en Windows. Las versiones de los paquetes se mantienen.

## Fase 0

- Solución modular C# con WPF y .NET 10 para Windows 11 x64.
- Pantallas Inicio y Preferencias con español, inglés y temas claro y oscuro.
- Preferencias locales JSON, rotación del registro y pruebas unitarias.
- Dependencias bloqueadas y documentación técnica inicial.
