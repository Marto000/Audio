# AudioControl 1.0.0-rc.6A · Gaming

Base `89cef0e`. Extrae cada ZIP de `artifacts/distribution` en su propia carpeta. Comprueba el SHA-256 contiguo.

| ZIP | Inicio desde la carpeta extraída |
| --- | --- |
| `AudioControl-1.0.0-rc.6A-win-x64.zip` | `.\app\AudioControl.App.exe` |
| `AudioControl-1.0.0-rc.6A-validation-win-x64.zip` | `.\app\AudioControl.App.exe --validate-experimental` |

Gaming está disponible en ambas ediciones. La validación experimental mantiene las restricciones y preferencias independientes. Si abres ambas a la vez, asigna atajos distintos.

## Uso

- **Ctrl+Alt+A** muestra u oculta la ventana encima de la aplicación en primer plano. Se abre arriba a la derecha al 94 % de opacidad. En Configuración → Modo Gaming elige una de las cuatro esquinas, opacidad del 45 al 100 % y atajo. Guarda los cambios. Vaciar el atajo desactiva el acceso. Un conflicto conserva el registro anterior.
- **Escape** se registra solo mientras se muestra el panel. Si está ocupado, usa el atajo o el botón de cierre. El panel aparece sin activarse. Después de interactuar intenta devolver el foco a la ventana original solo si sigue siendo válida y Gaming aún tiene el foco. Cambiar a otra aplicación cierra el panel.
- Despliega la salida o entrada para cambiar el dispositivo principal. El volumen general y el de entrada corresponden al rol multimedia. Selecciona un perfil y pulsa Aplicar. SalvaOídos conserva el comportamiento de rc.5.
- Se muestran aplicaciones con picos positivos medidos por Core Audio, incluidos niveles inferiores al 0,5 %. No se filtran por favorito, visibilidad, búsqueda ni dispositivo. Se excluyen sonidos del sistema. Una sesión sin medidor disponible no puede acreditar señal. Las sesiones de la misma aplicación identificada se controlan juntas. Se respetan los bloqueos y límites.
- Se añaden filas al final en orden de detección. Se retiran tras diez segundos sin señal, aplazando la retirada durante un ajuste. Una sesión desaparecida pierde sus controles inmediatamente. Ocultar el panel desconecta sus actualizaciones y libera Escape. La ventana principal conserva sus propios medidores.

## Resultados automatizados

Compilación Release correcta. Pasaron 11 pruebas específicas y 584 de 584 en la suite completa, sin omisiones. Las dos ediciones superaron integridad, comprobación de restricciones, instalación, actualización, recuperación, rechazo de archivos ajenos y desinstalación temporal. Las pruebas de Gaming usaron sesiones y registros de atajos simulados.

## Validación física pendiente

Probar en juego con ventana y sin bordes. Comprobar la apertura sin robo de foco, el cierre con Escape tras ajustar volumen y el cambio con Alt+Tab. Verificar posición con dos monitores, atajos en conflicto, señal tenue y sostenida, pausa de diez segundos y silencio por aplicación. Comprobar perfiles y selección de dispositivos con el equipo autorizado.

La ventana WPF es independiente. No usa inyección, interceptación gráfica ni modificaciones del juego. No se garantiza visibilidad en pantalla completa exclusiva. No se modificaron los motores de reducción de ruido ni de cancelación de eco.
