# Guía de trabajo de AudioControl · Metodología Relámpago intensiva

- Prioriza la implementación funcional en bloques autorizados. Inspecciona solo el contexto relevante, reutiliza lo existente y evita investigaciones redundantes. Actualiza únicamente la documentación necesaria.
- Aplaza la validación física, el rendimiento exhaustivo, las pruebas prolongadas y las revisiones no críticas hasta el cierre correspondiente o el lanzamiento. Para adelantar una validación física imprescindible por bloqueo o riesgo relevante, espera la autorización del propietario. Conserva los protocolos y registra los pendientes.
- Decide de forma autónoma la implementación ordinaria, corrige errores y refactoriza cuando el beneficio sea verificable. Si hay un bloqueo aislado, documenta su alcance y continúa el trabajo independiente autorizado.
- Solicita aprobación ante dependencias nuevas, licencias comerciales sin verificar, costes, cambios estratégicos de producto, incompatibilidades de arquitectura, riesgos relevantes de seguridad o privacidad, operaciones destructivas, instalación de controladores o modificaciones de Windows. Mantén el presupuesto y alcance autorizados.
- Usa como máximo dos subagentes simultáneos y solo cuando el propietario autorice el trabajo en paralelo y haya un ahorro significativo de tiempo o recursos. Separa responsabilidades y archivos, ejecuta en paralelo solo tareas independientes y verifica personalmente la integración. Sin autorización, trabaja sin subagentes.
- Mantén Windows 11 x64, C#, .NET 10, WPF y MVVM. Mantén Core independiente de Windows, la interfaz y la infraestructura.
- Guarda las cadenas de interfaz en los recursos español e inglés. Usa recursos dinámicos para los colores de los dos temas.
- Mantén la aplicación local. Evita telemetría, privilegios elevados, controladores virtuales y cambios del sistema durante las pruebas.
- Documenta licencias, dependencias transitivas y riesgos de APIs no documentadas antes de incorporarlas.
- Agrupa los cambios confirmados en una entrega. Durante el desarrollo ejecuta solo las comprobaciones imprescindibles y las pruebas específicas. Reutiliza evidencia vigente y evita repetir validaciones sin un cambio que las justifique. Reserva la suite completa para el cierre de cada bloque. Verifica con los scripts y comandos del README. Mantén los datos de las pruebas en directorios temporales.
- Mide tiempo transcurrido y resultados verificables de productividad cuando sea posible. Mantén documentación concisa sin duplicidades e informes finales compactos.
- Propón mensajes de commit en español. Deja los commits y la publicación bajo control del propietario del repositorio.
