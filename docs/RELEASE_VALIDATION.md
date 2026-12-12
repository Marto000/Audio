# Campaña final de AudioControl

La candidata rc.1 se conserva como referencia histórica con runtime 10.0.13. La campaña de lanzamiento requiere rc.2 con runtime 10.0.16 verificado.

Prepara la hoja una sola vez por candidata. El script comprueba el SHA-256 exterior y todos los archivos del manifiesto sin extraer ni ejecutar el ZIP. Conserva el SHA-256 suministrado por el responsable junto al ZIP. Desde la raíz:

```powershell
.\scripts\campana-final.ps1 -Paquete .\artifacts\distribution\AudioControl-1.0.0-rc.2-win-x64.zip
```

Completa `artifacts/validation/AudioControl-1.0.0-rc.2-win-x64/resultados.csv` tras ejecutar cada grupo. Usa `aprobado`, `fallido`, `bloqueado` o `pendiente`. En **Evidencia** registra versión de Windows, tipo de dispositivo o conexión, observaciones y restauración según proceda. Usa identificadores locales de caso y métricas agregadas. Excluye credenciales, nombres de usuario, identificadores de dispositivos, capturas de voz y archivos de audio. El resumen devuelve 1 si queda algún caso distinto de `aprobado`.

```powershell
.\scripts\campana-final.ps1 -Resultados .\artifacts\validation\AudioControl-1.0.0-rc.2-win-x64\resultados.csv
```

## Preparación

- **A1.** Ejecutar `.\scripts\auditar.ps1` en un entorno autorizado con acceso a los orígenes NuGet. Revisar también los avisos del runtime .NET y Windows Desktop fijado en `Directory.Build.props`, incluidos sus componentes autónomos. Anotar fecha, versión y estado. Un resultado no concluyente queda bloqueado. [Dependencias y diagnóstico](DEPENDENCIES.md) · [Avisos de seguridad de .NET](https://github.com/dotnet/announcements/issues)
- Realizar una sesión con un entorno Windows 11 x64 limpio y una cuenta de prueba. Preparar dos salidas cableadas independientes, hasta cuatro destinos para 3G, una entrada USB o analógica y, si está disponible, una Bluetooth. Usar material local autorizado, niveles bajos y dos sonidos distinguibles. Registrar una vez los niveles, silencios y roles iniciales. Preparar una referencia común e instrumental para G.
- Ejecutar primero la candidata comercial y luego, por separado, la compilación Release de desarrollo del mismo código. Cerrar una antes de iniciar la otra. Autorizar previamente cualquier intervención en Windows y cualquier captura experimental. Registrar impedimentos sin elevar privilegios ni instalar controladores.

## Candidata comercial

| Caso | Acciones agrupadas | Criterio |
| --- | --- | --- |
| C1 | Arrancar el portable en equipo limpio. Instalar y actualizar por usuario con preferencias y un perfil de prueba. Reabrir tras cada paso. | Arranque autónomo y misma ruta instalada tras actualizar. Preferencias y perfil conservados. Avisos e integridad coincidentes. |
| C2 | Recorrer Inicio, Mezclador, Perfiles y Preferencias por teclado y Narrador. Comprobar foco, escalado, temas y ambos idiomas. Repetir el arranque pasando los tres argumentos de validación. | Controles alcanzables y comprensibles. Micrófono y duplicación experimentales ausentes. Enrutamiento experimental no disponible. El auxiliar no se distribuye. |
| C3 | Con una reproducción local, observar una conexión y desconexión y cambios externos de rol, volumen y silencio. Cambiar nivel de una sesión y un dispositivo, aplicar un perfil con un dispositivo ausente, probar un atajo ocupado y probar bandeja e inicio de sesión. Restaurar los ajustes anotados. | Inventario y notificaciones coherentes. Ausencias y conflictos informados. Inicio de sesión opcional y bandeja funcional. Los ajustes y roles de prueba se restauran. |

## Ensayos experimentales en desarrollo

| Caso | Acciones agrupadas y evidencia mínima |
| --- | --- |
| D1 | Cerrar las comprobaciones 2C pendientes en el entorno admitido. Verificar persistencia y restauración de la preferencia del caso de Chrome autorizado. Comprobar el aviso o alternativa oficial al encontrar una aplicación empaquetada o fuera del alcance admitido. Registrar las limitaciones sin ampliar la escritura privada. [Matriz de compatibilidad](AUDIO_ROUTING_RESEARCH.md) |
| D2 | G. Con referencia común, medir latencia acústica y desfase entre salidas. Registrar método, resolución y valores. [Pendientes de 3G](BLOCK_3_VALIDATION.md#requisitos-pendientes-de-aceptación-definitiva) |
| D3 | J. Si se autoriza expresamente la intervención, interrumpir y restaurar el servicio de audio con ambos modos de captura. Verificar parada, liberación, ausencia de recuperación automática y reinicio manual. |
| D4 | M. Repetir M5 con aplicación y cuatro destinos durante N4. Registrar CPU, ocupación, faltas, descartes, RAM, hilos, manejadores y tiempos físicos de inicio y parada. |
| D5 | N. Hacer cuatro montajes de 30 minutos con los mismos equipos: dispositivo con un destino (N1), dispositivo con cuatro (N2), aplicación con uno (N3) y aplicación con cuatro (N4). Anotar cada cinco minutos interrupciones, ocupación, faltas, descartes, deriva y recursos nativos. Aprovechar el final de cada montaje para ciclos de parada, recuperación y reinicio. |
| D6 | 4A–4D. Usar los mismos montajes y ejecutar el protocolo conjunto de captura, efectos, reconexión, suspensión, exclusión y coexistencia. Registrar formatos, tiempos, niveles y discontinuidades agregados. [Protocolo de micrófono](MICROPHONE_CAPTURE.md#validación-física-conjunta-4a4d) |

Durante cada montaje N, identificar el PID de la instancia de desarrollo en el Administrador de tareas y lanzar el muestreo en otra consola. El script guarda CPU acumulada, memoria residente y privada, hilos y manejadores cada cinco minutos. Cambiar **N1** por el escenario correspondiente y sustituir el PID de ejemplo:

```powershell
.\scripts\campana-final.ps1 -Resultados .\artifacts\validation\AudioControl-1.0.0-rc.2-win-x64\resultados.csv -Escenario N1 -Proceso 1234
```

Al terminar, confirmar la restauración de niveles, roles, perfiles, atajos y estado de inicio de sesión. Registrar los casos bloqueados y la evidencia que falta. 4E conserva la referencia en simulación. 4F y 4G siguen aplazadas a revisión estratégica. La firma de distribución y la publicación comercial requieren decisiones posteriores.

## Bloque 8 · comprobaciones físicas pendientes

Usar una candidata que incorpore el bloque 8. El ZIP rc.2 anterior no contiene estos cambios.

- Mover la ventana entre pantallas de distinta escala, desconectar la secundaria y comprobar recuperación, maximización, bandeja y siempre visible con los tres formatos.
- Revisar temas claro, oscuro, automático y alto contraste, teclado, lector de pantalla, menús y textos ES/EN.
- Con niveles iniciales anotados y reproducción en pausa, comprobar Ctrl + rueda, desplazamiento normal, bloqueo, máximo, cambios externos y perfiles desde la ventana, bandeja y atajos. Verificar que navegar y restablecer apariencia no escriben audio.
- Revisar favoritos y recuperación de ocultos, identidad tras reconexión y reinicio, cambios de salida y picos de sesiones con señal real. Confirmar que no se muestra actividad inventada cuando falta la medición.
- En los tres modos, recorrer las tarjetas y los menús con teclado. Probar ocultación y recuperación con clic, doble clic, teclado y menú, también tras reiniciar Explorer o retirar una pantalla.
- Contrastar los formatos y periodos informados en Diagnóstico con el dispositivo. Verificar los casos sin señal, sin captura o con datos ausentes, el etiquetado de la latencia estimada y la copia manual en ambos idiomas. Confirmar que la edición pública mantiene las restricciones en Desarrollador.
- Revisar A3.2 en el ejecutable, accesos directos, ventana y barra de tareas con varias escalas DPI. Alternar bandeja clara, oscura y alto contraste con el tema de la aplicación fijado y confirmar la legibilidad del icono tras reiniciar Explorer.
