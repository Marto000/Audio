# Validación física del bloque 3

Cada fase se verifica con pruebas automatizadas y PCM sintético. Las pruebas físicas exhaustivas se concentran en 3G. Una comprobación física intermedia requiere que sea imprescindible para resolver una duda de viabilidad y que el propietario la autorice.

## Comprobaciones físicas mínimas de 3A

El propietario confirmó las seis comprobaciones siguientes. El cierre automatizado de 3A se verificó con 216 pruebas y flujos simulados.

| Comprobación | Resultado comunicado por el propietario |
| --- | --- |
| Inicio manual | Completada |
| Reproducción del original | Completada |
| Reproducción secundaria simultánea | Completada |
| Ausencia de distorsión grave y realimentación observada | Completada |
| Parada sin interrumpir el original | Completada |
| Parada segura al desconectar el destino | Completada |

## Pendientes de 3A, trasladadas a 3G

- Comprobar la captura deshabilitada en el arranque ordinario y el rechazo físico de un origen que también se intenta seleccionar como destino.
- Validar niveles bajos, conservación de roles, volumen y silencio, pausa y reanudación del original y reinicio manual tras reconectar.
- Desconectar el origen, cerrar la aplicación con el motor activo, comprobar la liberación nativa y repetir los ciclos con diferentes controladores.
- Probar formatos reales 44,1/48 kHz, mono/estéreo, un formato incompatible y el efecto de distintas conexiones. Medir el retardo audible por separado de la ocupación de los búferes.
- Ejecutar al menos 30 minutos con dos salidas físicas. Registrar CPU, RAM, hilos, manejadores, faltas, descartes, cortes y deriva cada cinco minutos.
- Repetir Inicio, Mezclador y Configuración tras la prueba y confirmar la continuidad de sus controles.

Utilizar niveles bajos y una señal local autorizada. El par previsto es **LG ULTRAGEAR+** y **CORSAIR VIRTUOSO XT**. Si un perfil o formato impide la prueba, comenzar con dos endpoints cableados independientes. Anotar los valores del sistema antes de probar y restaurar los que se hayan cambiado manualmente.
