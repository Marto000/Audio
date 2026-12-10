# Guía de trabajo de AudioControl

- Limita cada cambio a la fase autorizada. La fase 0 termina con el esqueleto WPF, las preferencias y las pruebas. Solicita autorización antes de iniciar la fase 1.
- Mantén Windows 11 x64, C#, .NET 10, WPF y MVVM. Mantén Core independiente de Windows, la interfaz y la infraestructura.
- Guarda las cadenas de interfaz en los recursos español e inglés. Usa recursos dinámicos para los colores de los dos temas.
- Mantén la aplicación local. Evita telemetría, privilegios elevados, controladores virtuales y cambios del sistema durante las pruebas.
- Documenta licencias, dependencias transitivas y riesgos de APIs no documentadas antes de incorporarlas.
- Verifica con los comandos del README. Mantén los datos de las pruebas en directorios temporales.
- Deja la publicación y los commits bajo control del propietario del repositorio.
