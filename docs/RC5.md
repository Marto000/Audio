# AudioControl 1.0.0-rc.5

Base `ddd0045`. Extrae cada ZIP de `artifacts/distribution` en una carpeta distinta y ejecuta desde la raíz extraída.

| Edición | Inicio |
| --- | --- |
| Convencional | `.\app\AudioControl.App.exe` |
| Validación | `.\app\AudioControl.App.exe --validate-experimental` |

La edición de validación conserva preferencias independientes. La activación explícita mantiene las restricciones de identidad, compilación, ABI y rutas. Ningún experimento se promociona.

## Cambios y comprobaciones físicas pendientes

- **F06**. Si Windows devuelve el ID y el estado inactivo conocido, el fallo al leer solo el nombre se registra sin invalidar el inventario. Verificar el equipo afectado con el dispositivo desconectado. Los errores de enumeración, estado, nombre de dispositivos activos o sesiones siguen bloqueando las rutas que requieren inventario completo.
- **F07–F08 y F10**. Arrastrar el volumen y comprobar que desaparece el aviso transitorio y se conservan los errores. Revisar alias y nombre original, marcar un favorito y pasar a Compacto. Solo aparecen favoritos activos visibles, controles esenciales y parada de operaciones en curso.
- **F09**. Con una aplicación abierta, activar SalvaOídos en Configuración y comprobar el aviso y el pictograma. La sesión existente debe conservar su volumen. Abrir una sesión nueva, comprobar el 20 % y cambiarlo manualmente. Se respetan bloqueo y máximo. Desactivado de fábrica. Solo actúa al recibir una creación identificable de Windows. Si falta el aviso, una enumeración posterior no ajusta el volumen.
- **F11–F12**. En validación, iniciar manualmente una captura local y comprobar la categoría con señal. Revisar desconectados en Desarrollador. La reducción refuerza la atenuación de ruido grave estacionario y protege finales de sílaba durante 60 ms tras un ataque. A 48 kHz el ensayo sintético dio −10,08 dB de ruido y conservó el 97,20 % de amplitud del tono útil. Quedan pendientes inteligibilidad con voz real y coste en el equipo de destino.
- **F13 bloqueada**. El motor experimental trabaja con una referencia sintética. La captura carece de historial de reproducción sincronizado con sus tramas y de alineación validada de relojes y retardo. Se mantiene desconectado. Siguen bloqueados el transporte virtual y la monitorización audible.

## Validación automatizada

El ensayo de exclusión usa el mismo mecanismo de Windows con un nombre de mutex único por prueba. Así se comprueban contención y liberación sin competir con la aplicación abierta. La aplicación conserva el mutex de producción. No se realizaron pruebas físicas, auditorías nuevas ni mediciones generales de rendimiento.

Compilación Release correcta. Suite final de 578 pruebas superadas y ninguna omitida. Ambas ediciones superaron las comprobaciones de integridad, restricciones, instalación, actualización, recuperación, rechazo de archivos ajenos y desinstalación temporal. Cada ZIP incluye su suma SHA-256 en un archivo contiguo.
