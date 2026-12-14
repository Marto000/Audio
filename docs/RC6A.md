# AudioControl 1.0.0-rc.6A · Gaming

Base `89cef0e`. Extrae cada ZIP de `artifacts/distribution` en su propia carpeta. Comprueba el SHA-256 contiguo.

| ZIP | Inicio desde la carpeta extraída |
| --- | --- |
| `AudioControl-1.0.0-rc.6A-win-x64.zip` | `.\app\AudioControl.App.exe` |
| `AudioControl-1.0.0-rc.6A-validation-win-x64.zip` | `.\app\AudioControl.App.exe --validate-experimental` |

Gaming está disponible en ambas ediciones. La validación experimental mantiene las restricciones y preferencias independientes. Si abres ambas a la vez, asigna atajos distintos.

## rc.6B · Retorno al juego

Ambas ediciones de [rc.6B](../README.md) incluyen Gaming Universal. Al cerrar el panel se comprueban la ventana original, el proceso, el hilo y la propiedad del primer plano. Si la ventana se minimizó durante la apertura, se solicita [mostrarla sin activación](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-showwindow) y se espera hasta 120 ms en cuatro intervalos. Solo se pide el primer plano una vez si el panel aún lo conserva. Se comprueba de nuevo 150 ms después de ocultarlo. [Windows puede rechazar la activación](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setforegroundwindow). Usa Alt+Tab o la barra de tareas si falla. La bandeja puede mostrar un aviso silencioso.

Se probó con ventanas WPF y primer plano simulado, incluidos rechazo, cambio de proceso o hilo, reapertura y cambio de aplicación durante la recuperación. Pendiente probar Dying Light y CS2 con Escape, botón y atajo, también en pantalla completa exclusiva. Comprobar que Alt+Tab conserva la ventana seleccionada y repetir con la ventana independiente y los atajos globales.

## Gaming Universal · rc.6A.2

El paquete convencional `AudioControl-1.0.0-rc.6A.2-win-x64.zip` incluye F18 y F19 sobre `cb00394`. Se genera con `.\scripts\empaquetar.ps1 -Candidata rc.6A.2`.

- En Configuración → Modo Gaming, pulsa **Abrir ventana de audio** para probar la ventana independiente. Para usarla con Ctrl+Alt+A, marca la casilla y guarda. Permanece abierta al cambiar de aplicación, admite Alt+Tab y solo recibe Escape cuando tiene el foco. Minimizarla suspende sus medidores.
- Si Windows rechaza la activación del panel y la misma ventana válida sigue delante tras la comprobación, se abre la ventana independiente. La pantalla completa y la captura del ratón por un juego requieren selección manual si interfieren.
- Los seis atajos de salida y micrófono son opcionales y funcionan incluso sin atajo de panel. Ajustan el dispositivo multimedia en dos puntos o alternan su silencio. Si hay un conflicto al guardar, se mantienen los atajos anteriores. En el arranque siguen disponibles las combinaciones libres.

## Uso

- **Ctrl+Alt+A** muestra u oculta la ventana encima de la aplicación en primer plano. Se abre arriba a la derecha al 94 % de opacidad. En Configuración → Modo Gaming elige una de las cuatro esquinas, opacidad del 45 al 100 % y atajo. Guarda los cambios. Vaciar el atajo desactiva el acceso. Un conflicto conserva el registro anterior.
- **Escape** se registra solo mientras se muestra el panel. Si está ocupado, usa el atajo o el botón de cierre. En rc.6A el panel aparece sin activarse. Desde rc.6A.1 el atajo activa el panel y sitúa el foco en el botón de cierre. Usa Tab para recorrer los controles. Después de interactuar intenta devolver el foco a la ventana original solo si sigue siendo válida y Gaming aún tiene el foco. Cambiar a otra aplicación cierra el panel.
- Despliega la salida o entrada para cambiar el dispositivo principal. El volumen general y el de entrada corresponden al rol multimedia. Selecciona un perfil y pulsa Aplicar. SalvaOídos conserva el comportamiento de rc.5.
- Se muestran aplicaciones con picos positivos medidos por Core Audio, incluidos niveles inferiores al 0,5 %. No se filtran por favorito, visibilidad, búsqueda ni dispositivo. Se excluyen sonidos del sistema. Una sesión sin medidor disponible no puede acreditar señal. Las sesiones de la misma aplicación identificada se controlan juntas. Se respetan los bloqueos y límites.
- Se añaden filas al final en orden de detección. Se retiran tras diez segundos sin señal, aplazando la retirada durante un ajuste. Una sesión desaparecida pierde sus controles inmediatamente. Ocultar el panel desconecta sus actualizaciones y libera Escape. La ventana principal conserva sus propios medidores.

## Resultados automatizados de rc.6A

Compilación Release correcta. Pasaron 11 pruebas específicas y 584 de 584 en la suite completa, sin omisiones. Las dos ediciones superaron integridad, comprobación de restricciones, instalación, actualización, recuperación, rechazo de archivos ajenos y desinstalación temporal. Las pruebas de Gaming usaron sesiones y registros de atajos simulados.

## Validación física pendiente

Probar en juego con ventana y sin bordes. En rc.6A.2 comprobar que el juego sin bordes sigue visible, ajustar volumen con ratón y teclado, cerrar con Escape y verificar el retorno del foco. Repetir con Alt+Tab y confirmar que se respeta la nueva ventana. Registrar por separado el comportamiento en pantalla completa exclusiva. Probar también en CS2, con atajos de audio sin panel y ventana independiente. Verificar posición con dos monitores, atajos en conflicto, señal tenue y sostenida, pausa de diez segundos y silencio por aplicación. Comprobar perfiles y selección de dispositivos con el equipo autorizado.

La ventana WPF es independiente. No usa inyección, interceptación gráfica ni modificaciones del juego. No se garantiza visibilidad en pantalla completa exclusiva. No se modificaron los motores de reducción de ruido ni de cancelación de eco.
