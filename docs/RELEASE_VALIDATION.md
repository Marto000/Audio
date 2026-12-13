# Campaña final de AudioControl

## Bloque 10 · matriz consolidada

La candidata interna 1.0.0-rc.3 reúne los cambios hasta 9G. No se ha publicado. Se validaron localmente 562 pruebas, Release sin advertencias, bloqueo de argumentos experimentales, metadatos, iconos, integridad, instalación y reinstalación temporales, restauración ante fallo inducido, rechazo de un archivo ajeno y retirada manual simulada. El archivo de preferencias de prueba conservó su hash. Esto no sustituye la migración real desde una versión anterior.

| Sesión | Casos pendientes | Preparación compartida |
| --- | --- | --- |
| Antes de usar hardware | A1 | Repetir auditoría en línea y revisar versión, licencias y avisos. El cotejo local de caché no cierra A1 |
| Windows limpio, cuenta de prueba | C1–C3 | Una instalación, recorrido de la interfaz y prueba de bandeja, atajos, perfiles, dispositivos y restauración. Dejar instalada hasta C4 |
| Misma candidata | C4 y cierre de C1 | Comparación de juego y reposo. Desactivar inicio, desinstalar y comprobar conservación de datos y ausencia de proceso residual |
| Desarrollo, mismo equipo | D1–D3 | Rutas y desconexiones, sincronía y recuperación. Reservar cualquier interrupción de servicio para una ventana expresamente autorizada |
| Desarrollo, cuatro montajes N | D4–D6 | Aprovechar N4 para carga simultánea adicional tras medirlo en solitario. Reutilizar entradas para suspensión, reanudación, cierre y reinicio manual. Anexo 9E opcional y separado |

Las hojas nuevas usan el esquema 2, que añade C4. Las anteriores conservan sus diez casos. Cada ZIP nuevo necesita etiqueta y hoja propias. Registrar el hash y separar resultados físicos de las [mediciones instrumentadas y sintéticas](PERFORMANCE.md). Un fallo de seguridad, una restauración incorrecta o evidencia insuficiente impiden cerrar el caso.

Antes de vender, el titular debe confirmar identidad y contacto, derechos sobre marca e iconos, términos de uso, privacidad, soporte, devoluciones, canal y obligaciones de cada territorio. Pendientes la decisión de firma y el canal de entrega de hashes. Comprobar advertencias de SmartScreen y política de scripts sin desactivar protecciones. La aprobación técnica tampoco autoriza la publicación.

Prepara la hoja una sola vez por candidata. El script comprueba el SHA-256 exterior y todos los archivos del manifiesto sin extraer ni ejecutar el ZIP. Conserva el SHA-256 suministrado por el responsable junto al ZIP. Desde la raíz:

```powershell
.\scripts\campana-final.ps1 -Paquete .\artifacts\distribution\AudioControl-1.0.0-rc.3-win-x64.zip
```

Completa `artifacts/validation/AudioControl-1.0.0-rc.3-win-x64/resultados.csv` tras ejecutar cada grupo. Usa `aprobado`, `fallido`, `bloqueado` o `pendiente`. En **Evidencia** registra versión de Windows, tipo de dispositivo o conexión, observaciones y restauración según proceda. Usa identificadores locales de caso y métricas agregadas. Excluye credenciales, nombres de usuario, identificadores de dispositivos, capturas de voz y archivos de audio. El resumen devuelve 1 si queda algún caso distinto de `aprobado`.

```powershell
.\scripts\campana-final.ps1 -Resultados .\artifacts\validation\AudioControl-1.0.0-rc.3-win-x64\resultados.csv
```

## Preparación

- **A1.** Ejecutar `.\scripts\auditar.ps1` en un entorno autorizado con acceso a los orígenes NuGet. Revisar también los avisos del runtime .NET y Windows Desktop fijado en `Directory.Build.props`, incluidos sus componentes autónomos. Anotar fecha, versión y estado. Un resultado no concluyente queda bloqueado. [Dependencias y diagnóstico](DEPENDENCIES.md) · [Avisos de seguridad de .NET](https://github.com/dotnet/announcements/issues)
- Realizar una sesión con un entorno Windows 11 x64 limpio y una cuenta de prueba. Preparar dos salidas cableadas independientes, hasta cuatro destinos para 3G, una entrada USB o analógica y, si está disponible, una Bluetooth. Usar material local autorizado, niveles bajos y dos sonidos distinguibles. Registrar una vez los niveles, silencios y roles iniciales. Preparar una referencia común e instrumental para G.
- Ejecutar primero la candidata comercial y luego, por separado, la compilación Release de desarrollo del mismo código. Cerrar una antes de iniciar la otra. Autorizar previamente cualquier intervención en Windows y cualquier captura experimental. Registrar impedimentos sin elevar privilegios ni instalar controladores.

## Candidata comercial

| Caso | Acciones agrupadas | Criterio |
| --- | --- | --- |
| C1 | Arrancar el portable en equipo limpio. Instalar y actualizar por usuario con preferencias y un perfil de prueba. Reabrir tras cada paso. | Arranque autónomo y misma ruta instalada tras actualizar. Preferencias y perfil conservados. Avisos e integridad coincidentes. |
| C2 | Recorrer Inicio, Mezclador, Perfiles y Preferencias por teclado y Narrador. Comprobar foco, escalado, temas y ambos idiomas. Repetir el arranque pasando los tres argumentos de validación. | Controles alcanzables y comprensibles. Micrófono, aislamiento de voz, opciones de efectos en perfiles y duplicación experimentales ausentes. Enrutamiento experimental no disponible. Sin auxiliar de diagnóstico, controladores ni opción de enviar voz a otras aplicaciones. |
| C3 | Con una reproducción local, observar una conexión y desconexión y cambios externos de rol, volumen y silencio. Cambiar nivel de una sesión y un dispositivo, aplicar un perfil con un dispositivo ausente, probar un atajo ocupado y probar bandeja e inicio de sesión. Restaurar los ajustes anotados. | Inventario y notificaciones coherentes. Ausencias y conflictos informados. Inicio de sesión opcional y bandeja funcional. Los ajustes y roles de prueba se restauran. |
| C4 | Seguir el [protocolo A/B de videojuegos y reposo](PERFORMANCE.md#bloque-10--juego-y-reposo). Comprobar conexiones del PID, arranque y uso normal en bandeja. | Documentar medianas, dispersión, CPU, GPU, memoria, E/S y conexiones. Investigar cualquier transmisión no explicada. Dejar sin concluir diferencias inferiores al ruido de medida. |

En C2 combinar Normal, Compacto y Ultra, los tres modos, ambos temas e idiomas. Incluir Ctrl+F, Escape, Tab y Mayús+Tab, barras de volumen, cambio de pantalla con foco, mensajes sin sesiones, ausencia de perfiles y escalado entre monitores. En C3 comprobar ocultación, restauración de ventana, cierre desde bandeja y reinicio tras suspensión. Deshacer solo las modificaciones de la prueba, respetando cambios posteriores de terceros.

## Ensayos experimentales en desarrollo

| Caso | Acciones agrupadas y evidencia mínima |
| --- | --- |
| D1 | 9C. Reutilizar el [protocolo de 2C.3](../README.md#validación-física-de-2c3) con Chrome autorizado. Contrastar ambos roles, flujos abiertos y nuevos, persistencia, reconexión, cambio de instancia y duración del auxiliar. Verificar que Comunicaciones, volumen y silencio se conservan. Probar desactivación, conflicto externo, consulta sin escritura durante perfil o duplicación y alternativa de Windows para procesos ambiguos o fuera de alcance. [Matriz](AUDIO_ROUTING_RESEARCH.md#consolidación-9c) |
| D2 | G. Con referencia común, medir latencia acústica y desfase entre salidas. Registrar método, resolución y valores. [Pendientes de 3G](BLOCK_3_VALIDATION.md#requisitos-pendientes-de-aceptación-definitiva) |
| D3 | J. Si se autoriza expresamente la intervención, interrumpir y restaurar el servicio de audio con ambos modos de captura. Verificar parada, liberación, ausencia de recuperación automática y reinicio manual. |
| D4 | M. Repetir M5 con aplicación y cuatro destinos durante N4. Registrar CPU, ocupación, faltas, descartes, RAM, hilos, manejadores y tiempos físicos de inicio y parada. |
| D5 | N. Hacer cuatro montajes de 30 minutos con los mismos equipos: dispositivo con un destino (N1), dispositivo con cuatro (N2), aplicación con uno (N3) y aplicación con cuatro (N4). Anotar cada cinco minutos interrupciones, ocupación, faltas, descartes, deriva y recursos nativos. Aprovechar el final de cada montaje para ciclos de parada, recuperación y reinicio. |
| D6 | 9D, 9F y regresión 4A–4D. Comparar paso directo, reducción estacionaria y aislamiento a varias intensidades. Reutilizar los montajes para probar captura manual, efectos, perfiles, cambio de formato, reconexión, suspensión, parada en Ultracompacto, exclusión y coexistencia. Registrar formatos, tiempos, niveles y discontinuidades agregados. [Protocolo de micrófono](MICROPHONE_CAPTURE.md#validación-física-conjunta-4a4d) |

**Anexo opcional a D6 · 9E.** Seguir el [protocolo de pares virtuales](VIRTUAL_MICROPHONE_RESEARCH.md#campaña-final-y-condiciones-para-voz). Registrar por separado inspección pasiva y ensayo sintético autorizado. Si falta el par o la autorización, dejar el ensayo pendiente sin instalar software. Su resultado condiciona una posible integración futura y no acredita soporte público ni sustituye la regresión de 9D.

Durante cada montaje N, identificar el PID de la instancia de desarrollo en el Administrador de tareas y lanzar el muestreo en otra consola. El script guarda CPU acumulada, memoria residente y privada, hilos y manejadores cada cinco minutos. Cambiar **N1** por el escenario correspondiente y sustituir el PID de ejemplo:

```powershell
.\scripts\campana-final.ps1 -Resultados .\artifacts\validation\AudioControl-1.0.0-rc.3-win-x64\resultados.csv -Escenario N1 -Proceso 1234
```

Al terminar, confirmar la restauración de niveles, roles, perfiles, atajos y estado de inicio de sesión. Registrar los casos bloqueados y la evidencia que falta. 4E conserva la referencia en simulación. 4F y 4G siguen aplazadas a revisión estratégica. La firma de distribución y la publicación comercial requieren decisiones posteriores.

## Bloques 9A y 9B · comprobaciones agrupadas pendientes

Reutilizar C2 y D2–D5 sin duplicar los cuatro montajes N. En desarrollo usar `--validate-duplication` y empezar manualmente a nivel bajo. Mantener el tramo estable de 30 minutos separado de las interrupciones deliberadas.

| Grupo | Procedimiento y criterio |
| --- | --- |
| C2 y preparación de N1 | Verificar el bloqueo público en los tres modos. En desarrollo, entrar desde Básico, pasar a Profesional y Desarrollador y revisar ES/EN, formatos completo y compacto y parada en Ultracompacto. Comprobar límite y bloqueo de volumen, silencio individual y general y parada sin tocar la mezcla de origen. |
| D2 · N1 y N2 | Comparar compensación desactivada y activada con señal local y referencia común. Probar perfiles y retardos de 0, 50 y 150 ms en la salida adelantada, deteniendo antes de cambiar. Registrar dispersión y desfase medido por separado de cola, padding, ppm y percepción. Si falta referencia, dejar G pendiente. |
| D4 y D5 · N1–N4 | Incluir 44,1 y 48 kHz y salidas de distinto transporte cuando estén disponibles. Comprobar inicio sin falsas faltas, reproducción tras pausa, deriva, discontinuidades, cuadros ausentes y descartados por destino. Anotar chasquidos y hora del evento. Comparar recursos y cierre tras varios reinicios. Investigar cualquier crecimiento sostenido, pérdida o saturación. |
| D5 · N3 y N4 | Usar dos aplicaciones distinguibles. Verificar aislamiento del árbol, rechazo de ruta original coincidente y parada ante un conflicto sobrevenido o pérdida de identidad. Comprobar que el reinicio del proceso requiere volver a seleccionarlo. Detener al primer indicio de realimentación. |
| D3 y final de N2 y N4 | Desconectar un destino, reconectarlo y probar cambios de formato autorizados. Las demás copias deben continuar. Perder el origen o suspender debe detener el conjunto. Comprobar liberación, selección por identidad y reinicio manual tras recuperación. Reservar la intervención sobre el servicio para J con autorización expresa. |

Registrar en la hoja los casos no ejecutados y restaurar la configuración inicial. Las verificaciones automatizadas y el ZIP de comprobación no cierran los casos físicos.

## Bloque 8 · comprobaciones físicas pendientes

Usar una candidata que incorpore el bloque 8. El ZIP rc.2 anterior no contiene estos cambios.

- Mover la ventana entre pantallas de distinta escala, desconectar la secundaria y comprobar recuperación, maximización, bandeja y siempre visible con los tres formatos.
- Revisar temas claro, oscuro, automático y alto contraste, teclado, lector de pantalla, menús y textos ES/EN.
- Con niveles iniciales anotados y reproducción en pausa, comprobar Ctrl + rueda, desplazamiento normal, bloqueo, máximo, cambios externos y perfiles desde la ventana, bandeja y atajos. Verificar que navegar y restablecer apariencia no escriben audio.
- Revisar favoritos y recuperación de ocultos, identidad tras reconexión y reinicio, cambios de salida y picos de sesiones con señal real. Confirmar que no se muestra actividad inventada cuando falta la medición.
- En los tres modos, recorrer las tarjetas y los menús con teclado. Probar ocultación y recuperación con clic, doble clic, teclado y menú, también tras reiniciar Explorer o retirar una pantalla.
- Contrastar los formatos y periodos informados en Diagnóstico con el dispositivo. Verificar los casos sin señal, sin captura o con datos ausentes, el etiquetado de la latencia estimada y la copia manual en ambos idiomas. Confirmar que la edición pública mantiene las restricciones en Desarrollador.
- Revisar A3.2 en el ejecutable, accesos directos, ventana y barra de tareas con varias escalas DPI. Alternar bandeja clara, oscura y alto contraste con el tema de la aplicación fijado y confirmar la legibilidad del icono tras reiniciar Explorer.
