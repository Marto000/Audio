# Hoja de ruta

| Fase | Entrega prevista |
| --- | --- |
| 0 | Solución, interfaz inicial, preferencias, temas, traducciones, registro y pruebas |
| 1A | Inventario de entradas y salidas, roles, volumen y silencio de solo lectura, con observación de cambios |
| 1B | Control de volumen y silencio de endpoints activos. Validación automatizada con simulaciones y procedimiento manual con hardware |
| 1C | Cambio de dispositivos predeterminados y de comunicaciones con verificación de roles y alternativa oficial |
| 2A | Inventario y monitorización de sesiones de audio de solo lectura |
| 2B | Control de volumen y silencio de sesiones y grupos implementado. 19 pruebas físicas confirmadas |
| 2C.1 | Investigación y consulta experimental de solo lectura. Viabilidad parcial |
| 2C.2 | Selector experimental de Chrome con auxiliar aislado. 15 comprobaciones físicas confirmadas en 26300.10248 x64 |
| 2C.3 | Consolidación de persistencia, estados de salida y compatibilidad. 20 comprobaciones físicas confirmadas y escritura ordinaria experimental limitada a Chrome |
| 3A | Motor experimental de duplicación. Seis comprobaciones físicas mínimas confirmadas |
| 3B | Duplicación multidispositivo de una fuente y hasta cuatro destinos. Validación simulada completa y pruebas físicas en 3G |
| 3C | Volumen digital general e independiente, silencios y retorno a niveles seguros. Validación simulada, con pruebas físicas en 3G |
| 3D | Latencia por perfil, retardo manual y compensación de deriva. Simulaciones comparativas completadas. Caracterización acústica instrumental pendiente |
| 3E | Duplicación por árbol de una aplicación de identidad verificada. Pruebas simuladas y validación física en 3G |
| 3F | Cierre técnico verificado. Supervisión de trabajadores, aislamiento de fallos y recuperación manual. Resultados físicos en el registro de 3G |
| 3G | 3G: validación funcional realizada; cierre provisional con evidencias y pruebas prolongadas pendientes. |
| 4A | Captura experimental WASAPI compartida completada |
| 4B | Reducción de ruido estacionario mediante DSP administrado, implementada |
| 4C | Estimación de actividad por energía y puerta de ruido, implementadas |
| 4D | Ganancia, compresión y limitación por muestra implementadas. 4A–4D superó la validación automatizada. Validación física aplazada a la campaña final |
| 4E | Referencia administrada de cancelación de eco en simulación. Integración con hardware pendiente de autorización |
| 4F | Ensayo con el par de Steam inconcluyente. Viabilidad revisada en 9E |
| 4G | Aplazada hasta revisión estratégica. Estudio de aislamiento de voz objetivo conservado |
| 4H | Campaña de validación física. Aplazada hasta la fase final |
| 5 | Perfiles locales, atajos configurables, bandeja e inicio automático opcional implementados. Validación física aplazada |
| 6 | Preparación comercial local. Paquete autónomo y portable Windows 11 x64, instalación local por usuario, verificación y avisos. Distribución comercial y validación física pendientes |
| 7 | Preparación técnica del lanzamiento. Campaña final unificada. rc.1 queda como referencia histórica no apta para lanzamiento. rc.2 generada con runtime 10.0.16 verificado y auditoría NuGet favorable. Pendientes la campaña física y la decisión de publicación. [Campaña final](RELEASE_VALIDATION.md) |
| 8 | Identidad A3.2 Marco premium integrada en ejecutable, ventana, barra de tareas, accesos directos y paquete, con dos variantes de bandeja. Interfaz grafito con tarjetas, tres formatos, modos Básico, Profesional y Desarrollador, diagnóstico copiable, recuperación desde la bandeja, temas, personalización por identidad, búsqueda, actividad y control del volumen implementados. [Guía de uso](../README.md) y [validación física aplazada](RELEASE_VALIDATION.md). Requiere una nueva candidata antes del lanzamiento. |
| 9A | Duplicación experimental consolidada para dispositivo o aplicación y hasta cuatro destinos. Captura por eventos, comprobación de rutas, cancelación y recuperación manual. [Motor](AUDIO_DUPLICATION_ENGINE.md) |
| 9B | Sincronización por destino, continuidad al perder el reloj, transiciones de ganancia y diagnóstico de faltas tras el prellenado. Calibración acústica y aceptación física pendientes. [Sincronización](AUDIO_SYNCHRONIZATION.md) · [Campaña final](RELEASE_VALIDATION.md) |
| 9C | Enrutamiento por aplicación consolidado. Identidad, control de cambios externos, restauración por rol y convivencia con perfiles y duplicación. Escritura experimental limitada a Chrome Win32 en 26300.10248 x64. [Matriz](AUDIO_ROUTING_RESEARCH.md#consolidación-9c) · [Aceptación física pendiente en D1](RELEASE_VALIDATION.md) |
| 9D | Captura WASAPI y procesamiento interno consolidados. Filtro paso alto, puerta, dinámica, diagnóstico y parámetros opcionales en perfiles. Sin salida virtual, IA ni eco en vivo. [Resultados sintéticos](MICROPHONE_PROCESSING.md) · [Aceptación física pendiente en D6](RELEASE_VALIDATION.md) |
| 9E | [Viabilidad B](VIRTUAL_MICROPHONE_RESEARCH.md). Inventario pasivo y ensayo sintético acotado en desarrollo. Envío de voz condicionado a licencia, transporte, privacidad y validación por receptor. Sin controlador propio |
| 9F | [Aislamiento adaptativo local](VOICE_ISOLATION_RESEARCH.md) implementado en desarrollo. Viabilidad A para DSP propio. Supresión neuronal y extracción de locutor pendientes. Regresión física en D6. Sin transporte de voz ni activación en el ZIP público |
| 9G | Candidata local 1.0.0-rc.3. [Mediciones](PERFORMANCE.md), carga diferida, medidores, cierre y recuperación de instalación. Memoria en segundo plano por encima del objetivo. Auditoría externa registrada en 10A |
| 10 | [Campaña final](RELEASE_VALIDATION.md) en curso sobre 4d34cef. A1 superada. Pendientes C1–C4, D1, D2 y D4–D6. Bloqueadas D3, D7 y D8. Ninguna promoción experimental. [Rendimiento y protocolo A/B](PERFORMANCE.md). Decisión comercial separada |

El bloque 4 queda cerrado provisionalmente con procesamiento de micrófono experimental y validación física aplazada. El bloque 5 es independiente de 4F y 4G.

Cada fase del bloque 3 incluye pruebas automatizadas. La aceptación definitiva del bloque 3 y el lanzamiento comercial requieren resolver los pendientes de G, J, M y N. Por decisión del propietario, las pruebas prolongadas se realizarán en la fase final del desarrollo. Una comprobación física intermedia requiere una necesidad de viabilidad y la autorización del propietario. [Registro de validación del bloque 3](BLOCK_3_VALIDATION.md)

La fase 1A incluye integración de solo lectura en Windows y simulación automatizada de cambios. Queda pendiente comprobar las notificaciones tras conexiones y desconexiones físicas y cambios externos de rol, volumen y silencio. El usuario confirmó las comprobaciones físicas pendientes de 1B y las ocho pruebas manuales de regresión de 1B.1. El usuario confirmó satisfactoriamente las 13 pruebas físicas de 1C. 2A incluye integración pasiva con sesiones reales. El usuario confirmó satisfactoriamente las 15 pruebas físicas de 2A. El usuario confirmó satisfactoriamente las 19 pruebas físicas de 2B. 2C.1 confirmó el getter moderno en 26300.10248 x64 y una asignación explícita de Chrome que persistió tras reabrirlo y reiniciar Windows. Se verificó la restauración desde Configuración. 2C.2 y 2C.3 aportaron la evidencia física de escritura y restitución en Chrome. La ampliación a otros productos, empaquetados y revisiones continúa pendiente. La secuencia posterior es provisional.
