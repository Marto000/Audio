# Decisiones

- Se usa SLNX, el formato de solución del SDK instalado. La aplicación se compila para x64 y las bibliotecas de preferencias y persistencia usan .NET sin WPF.
- La composición es explícita en App y los comandos usan ICommand. WPF y la biblioteca estándar cubren las necesidades de esta fase.
- Se referencia el módulo WASAPI de NAudio para limitar el árbol de dependencias de audio. El proyecto queda preparado para añadir adaptadores.
- Las preferencias son por usuario y se almacenan en LocalAppData. Los valores iniciales son español y tema claro. Los cambios se aplican tras guardarlos.
- Se usa xUnit con VSTest. Los archivos de bloqueo de NuGet fijan el árbol resuelto.

## Pendientes

- Determinar cómo cambiar los dispositivos predeterminados y asignar salidas por aplicación con APIs compatibles y mantenibles. Evitar asumir soporte oficial de interfaces privadas como IPolicyConfig.
- Validar qué capturas y rutas admite WASAPI en cada escenario, incluidas las limitaciones de contenido protegido, modo exclusivo y dispositivos Bluetooth. La captura de loopback de endpoint obtiene la mezcla que se reproduce en él.
- Evaluar deriva entre relojes, búferes y resincronización antes de comprometer objetivos de latencia.
- Elegir formato de distribución, tratamiento de avisos de licencia y política de arranque automático antes de publicar.

[Core Audio](https://learn.microsoft.com/windows/win32/coreaudio/core-audio-apis-in-windows-vista) · [Captura loopback](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording)
