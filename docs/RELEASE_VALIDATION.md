# Campaña final de AudioControl · bloque 10

La candidata local es [rc.7](../README.md). Se mantiene la campaña reducida de [rc.4](RC4.md). Las dos ediciones superaron la verificación de manifiesto, versión, bloqueo de argumentos, actualización y restauración en directorios temporales con preferencias sintéticas. Quedan pendientes firma y pruebas físicas. Se conserva debajo el registro histórico de rc.3.

**Candidata local 1.0.0-rc.3, Windows 11 x64, base 4d34cef.** La edición pública sigue sin firma y sin publicar. Estado inicial de la campaña del 13/12/2026 en la hoja de rc.3, con A1 superada, nueve casos pendientes y tres bloqueados. Ningún resultado físico nuevo.

## Evidencia automática y externa

| Área | Resultado y alcance |
| --- | --- |
| 10A · A1 superada | El propietario confirmó la auditoría externa de NuGet sobre los seis proyectos sin vulnerabilidades detectadas en los orígenes consultados. Sin repetir la consulta. La versión autónoma 10.0.16 coincide con la [versión de seguridad de Microsoft](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json). [Licencias y versiones](DEPENDENCIES.md) |
| 10A · C1 parcial | SHA-256 exterior y manifiesto de 271 entradas comprobados. Actualización temporal del ZIP 9F al ZIP rc.3 con ambos árboles verificados, respaldo intacto y mismo SHA-256 del archivo de preferencias con perfil sintético. Se comprobaron los cinco archivos de avisos y licencias, incluido NAudio. El árbol de 4d34cef coincide con el verificado en 9G. Se conserva la evidencia de restauración ante fallo inducido, rechazo de archivos ajenos, retirada temporal, metadatos, iconos y restricciones públicas |
| 10B · C2 parcial | 36 combinaciones WPF fuera de pantalla de tres modos, tres formatos, dos idiomas y dos temas explícitos con controles simulados. Visibilidad, nombres accesibles, tabulación, salida de Ultra y ausencia de escrituras. Pruebas independientes de Esc, mensajes de bandeja, contraste de iconos y cálculo de posición con cambios de DPI y pérdida de pantalla. Falta interacción real |
| 10C y 10D | Pruebas de roles, sesiones, perfiles, exclusión, desconexión, recuperación, coincidencia de origen y destino, fallos y sincronización. Cuatro variantes de 100 ciclos simulados de recuperación. Para voz, solo pruebas sintéticas. Se conservan las comprobaciones físicas históricas de 1B–2C y [3G](BLOCK_3_VALIDATION.md). Las regresiones pendientes se agrupan abajo |
| 10E | [Mediciones, estabilidad y metodología de juego](PERFORMANCE.md). Se verificó el tratamiento de los cinco estados, evidencia obligatoria, orden y número de parejas, métricas incompletas, percentiles incoherentes, mediana y dispersión con datos simulados separados. La plantilla real de juego permanece vacía |

Release compiló sin errores ni advertencias. Pasaron 565 de 565 pruebas, incluidas tres pruebas nuevas de la matriz de formatos y las variantes extendidas de captura simulada por aplicación y DSP estéreo. La validación completa tardó 93,9 s. Se usó restauración bloqueada con caché y NuGetAudit=false limitado al proceso de compilación. No se repitió la auditoría externa. No se detectaron defectos del producto que requiriesen regenerar la candidata.

El ZIP de 60.527.317 bytes se identifica con SHA-256 `E4E0E95DDC8D98067D4732E82140FCE705C9084D4862C33AE0E426D768AA3B3B`. Evidencias locales bajo `artifacts/phase10-*.log`. No incluirlas en la distribución. La instalación activa ocupa 139.720.682 bytes lógicos, más las copias anteriores que se decida conservar.

## Cómo registrar la campaña

Desde la raíz, en PowerShell, usar la hoja ya preparada. El primer comando de verificación del ZIP solo hace falta si cambia de equipo o se vuelve a copiar el archivo.

```powershell
$zip = '.\artifacts\distribution\AudioControl-1.0.0-rc.3-win-x64.zip'
$hoja = '.\artifacts\validation\AudioControl-1.0.0-rc.3-win-x64\resultados.csv'
.\scripts\campana-final.ps1 -Paquete $zip
.\scripts\campana-final.ps1 -Resultados $hoja
```

Editar Estado y Evidencia en el CSV UTF-8 o comunicar por chat una línea por caso. Ejemplo de formato para una prueba aún sin hacer, `C2 | pendiente | falta segundo monitor | sin cambios`. Incluir una vez versión de Windows, tipo de conexiones y condiciones. Ante fallo, indicar acción, resultado esperado, resultado observado y restauración. Excluir nombres personales, IDs, rutas privadas, conversaciones y audios.

- **superada** requiere todos los criterios del caso y evidencia.
- **fallida** indica un criterio incumplido. Detener ante realimentación, volumen inesperado, pérdida de control o exposición de datos.
- **pendiente** indica que falta ejecutar o completar la prueba.
- **bloqueada** requiere explicar el requisito ausente.
- **no aplicable** solo se admite en D8 si se descarta justificadamente el anexo opcional. No disponer de hardware para un caso obligatorio lo deja bloqueado.

El esquema 3 separa D7 y D8 de D6 y conserva la lectura de hojas anteriores. El resumen distingue candidata y experimentos. Devuelve 1 mientras haya casos abiertos y 0 cuando la campaña está completa. Los errores de formato se notifican expresamente. No se sobrescriben resultados ni se concede autorización de publicación.

## Guía del propietario

Usar una cuenta de prueba. Anotar primero salida y entrada por rol, volúmenes, silencios, rutas, perfiles, atajos e inicio con Windows. Reservar la reproducción y el micrófono para la intervención manual indicada. No instalar componentes, elevar privilegios, desactivar SmartScreen ni modificar efectos globales. Cerrar una edición antes de abrir la otra.

### 1. Equipo limpio y escritorio · C1 y C2

1. En Windows 11 x64 limpio, comprobar con `Get-FileHash` el ZIP recibido contra la huella de confianza. Extraerlo completo. Abrir `app\AudioControl.App.exe` sin instalar .NET. Si Windows lo impide, registrar el aviso y detenerse. Cerrar y ejecutar `.\Instalar.ps1 -Instalar` desde la carpeta extraída. Abrir `%LOCALAPPDATA%\Programs\AudioControl\app\AudioControl.App.exe`. En Profesional crear un perfil de prueba y cambiar idioma y tema. Cerrar, reinstalar y reabrir. Deben conservarse ruta, perfil, preferencias y copia anterior. Si hay una edición anterior de prueba verificada, hacer la actualización desde ella.
2. En la misma sesión, recorrer Inicio, Mezclador, Perfiles, Preferencias y Diagnóstico cuando proceda. Pasar por Básico, Profesional y Desarrollador, Completo, Compacto y Ultracompacto. Alternar ES/EN, claro, oscuro y automático. Usar Tab, Mayús+Tab, Enter, Espacio, Ctrl+F, Esc y Narrador. Comprobar foco, textos sin recortes, desplazamiento, búsqueda vacía, bloqueo y límite de volumen. Cambiar de pantalla y escala si hay dos monitores, probar retirada del secundario y reapertura. Comprobar recuperación dentro del área de trabajo, iconos, menú y restauración desde bandeja por clic y teclado. No deben aparecer capturas ni rutas experimentales en ningún modo. En Diagnóstico contrastar formatos y datos ausentes, verificar la distinción de latencias estimadas y probar la copia manual solo con datos de prueba. Si procede, comprobar el alto contraste existente sin cambiar ajustes globales.
3. Probar el icono y la recuperación de la bandeja tras el siguiente inicio normal del escritorio. Dejar instalada hasta terminar C4. Si el equipo limpio no está disponible, marcar C1 bloqueada y avanzar con C2–C4 en el equipo de prueba. Si falta un monitor, anotar qué parte de C2 sigue sin validar.

### 2. Audio normal y restauración · C3

Con dos salidas, dos entradas para alternar roles y dos aplicaciones locales distinguibles, reproducir a bajo nivel. Cambiar salida y entrada principales y de comunicaciones por separado. Verificar los roles en Windows y que los demás no cambian. Ajustar volumen y silencio de un dispositivo y de una aplicación. Comprobar que solo cambia el destino elegido. Cambiar un nivel externamente y observar la actualización. Desconectar y reconectar un dispositivo, probar favoritos, perfil con una ausencia y atajo ocupado. La aplicación debe informar del conflicto y conservar el resto. Probar suspensión, reanudación, cierre y reapertura. Verificar el inicio opcional solo en cuenta de prueba. Deshacer atajos y perfil temporales, restaurar roles y niveles anotados y respetar cambios posteriores ajenos.

### 3. Reposo, juego y retirada · C4 y cierre de C1

1. Con la instalada abierta, localizar su PID en Administrador de tareas y ejecutar `.\scripts\campana-final.ps1 -Resultados $hoja -Escenario C4 -Proceso 1234` sustituyendo 1234. Dejar diez minutos en bandeja. Revisar también el Monitor de recursos al abrir, navegar y ocultar. Se espera ausencia de tráfico de la aplicación y recursos estables. El muestreo por PID no detecta necesariamente conexiones fugaces.
2. Seguir el [protocolo A/B](PERFORMANCE.md#bloque-10--juego-y-reposo) con un juego local y cinco parejas. Entregar `juego.csv`, avisos y observaciones de tirones. No mezclar mediciones de desarrollo con las de rc.3.
3. Desactivar el inicio de prueba desde esa instalación, elegir Salir en bandeja y comprobar que el proceso termina. Retirar solo las carpetas instaladas y copias de prueba identificadas según LEEME.txt. Confirmar que no quedan procesos y que los datos de usuario se conservan aparte. No borrar datos originales.

### 4. Enrutamiento · D1

Usar la compilación Release de desarrollo del mismo código. Desde la raíz, definir `$dev = '.\AudioControl.App\bin\Release\net10.0-windows\AudioControl.App.exe'`. Solo para Chrome Win32 y Windows 11 x64 26300.10248, abrir con `& $dev --validate-routing`. Anotar la ruta inicial, cambiar a la segunda salida y comprobar flujos abiertos y nuevos, persistencia, conflicto externo, reconexión y cambio de instancia. Verificar que Comunicaciones, volumen y silencio se conservan. Restituir la ruta inicial y probar `--disable-routing` en otra apertura. En revisiones distintas comprobar solo el rechazo y la alternativa de Windows. No forzar escrituras. [Alcance de 9C](AUDIO_ROUTING_RESEARCH.md#consolidación-9c).

### 5. Duplicación, latencia y estabilidad · D2, D4 y D5

Abrir con `& $dev --validate-duplication`. Elegir origen y destinos distintos sin retornos. Pulsar Iniciar duplicación a nivel bajo. Para cuatro destinos hacen falta cuatro salidas independientes además de la ruta original. Realizar estos cuatro montajes una vez cada uno.

| Montaje | Origen | Destinos | Aprovechar para |
| --- | --- | ---: | --- |
| N1 | Dispositivo | 1 | Volumen y silencio de copia sin cambiar origen |
| N2 | Dispositivo | 4 | Sincronía y desconexión de un destino |
| N3 | Aplicación | 1 | Aislar una aplicación de una segunda y reiniciar el proceso |
| N4 | Aplicación | 4 | Repetir M5 con CPU, tiempos y búferes y después comprobar coexistencia |

- Para cada montaje iniciar en otra consola `.\scripts\campana-final.ps1 -Resultados $hoja -Escenario N1 -Proceso 1234` con el código y PID correctos. Mantener 30 minutos estables. Cada cinco minutos anotar ocupación, faltas, descartes, deriva, cortes y distorsión. Registrar tiempos de inicio y parada. Se esperan colas acotadas, audio estable y liberación al parar. Conservar los CSV. Si se interrumpe una medición, renombrar el CSV incompleto antes de repetirla.
- Fuera del tramo estable, probar 44,1 y 48 kHz cuando estén disponibles, perfiles, compensación y retardos de 0, 50 y 150 ms en la salida adelantada, deteniendo antes de cambiar. D2 requiere instrumental con referencia temporal común. Comunicar latencia, desfase, resolución y dispersión. Los búferes y la percepción por sí solos no miden el desfase acústico.
- Al final de N2 y N4, retirar y reconectar un destino. Las demás copias deben seguir. Comprobar rechazo de la ruta de origen y parada ante pérdida del origen, proceso o suspensión. Reanudar solo a mano. Restaurar conexiones y formatos. D3 permanece bloqueada. No interrumpir servicios de Windows.

### 6. Micrófono y coexistencia · D6

Solo bajo control del propietario, con entrada USB o analógica y auriculares, usar `& $dev --validate-duplication --validate-microphone` para aprovechar el final de N4. Abrir y seleccionar no debe iniciar captura. Pulsar Iniciar captura manualmente. Usar únicamente señales propias en un entorno privado. Comparar medidores en paso directo, reducción estacionaria y aislamiento adaptativo al 10, 80 y 100 %. Probar pausas, ventilador, teclado, habla suave y cambios de entorno. Verificar exclusión de modos, techo, perfiles de efectos, parada independiente en Ultra, retirada y suspensión sin reactivación. Anotar formato, picos, atenuación, descartes, discontinuidades y recursos. Detener ambas funciones, quitar el perfil y restaurar el entorno. Repetir con Bluetooth solo si se dispone de él. [Detalle de D6](MICROPHONE_CAPTURE.md#validación-física-conjunta-4a4d).

## Decisión por funcionalidad experimental

| Función | Decisión para rc.3 | Evidencia necesaria para reconsiderarla |
| --- | --- | --- |
| Rutas por aplicación 9C | Mantener restringidas | D1, ABI y revisión de compatibilidad por versión |
| Duplicación completa | Mantener en desarrollo | D2–D5 con origen de dispositivo, recuperación y estabilidad |
| Duplicación por aplicación | Mantener en desarrollo | D2–D5 con N3 y N4, identidad, exclusión y protección ante retornos |
| Cuatro destinos, sincronización y retardos | Mantener en desarrollo | Medición instrumental y métricas de N2 y N4 |
| Captura y DSP convencional 9D | Mantener en desarrollo | D6, permisos, liberación y calidad del flujo procesado en D7 |
| Aislamiento adaptativo 9F | Mantener en desarrollo | D6 y D7. La simulación no acredita inteligibilidad ni separación de voces |
| Monitorización audible y eco en vivo | D7 bloqueada | Solo existen medidores y referencia sintética. Falta escucha comparativa autorizada y segura. No conectar retornos |
| Cable virtual 9E | D8 bloqueada | Solo si ya hay un par compatible y autorización específica, seguir el [protocolo sintético](VIRTUAL_MICROPHONE_RESEARCH.md#campaña-final-y-condiciones-para-voz). Sin instalar controladores ni transportar voz |

La hoja separa el estado de la edición pública del de desarrollo. No se habilita ninguna función experimental. Antes de vender siguen pendientes la identidad y contacto del titular, derechos sobre marca e iconos, condiciones, privacidad, canal, soporte, devoluciones, obligaciones territoriales y decisión de firma. La aprobación técnica y la publicación son decisiones separadas.
