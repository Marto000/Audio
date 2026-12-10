# Arquitectura

| Proyecto | Responsabilidad | Referencias internas |
| --- | --- | --- |
| AudioControl.App | Ventana, navegación, ViewModel, traducciones, temas y composición en el arranque | Core, Audio, Infrastructure |
| AudioControl.Core | Modelo de preferencias y contrato de persistencia | Ninguna |
| AudioControl.Audio | Proyecto reservado para adaptadores Core Audio y WASAPI | Core |
| AudioControl.Infrastructure | Preferencias JSON y registro local rotativo | Core |
| AudioControl.Tests | Pruebas unitarias de persistencia y registro en directorios aislados | Core, Infrastructure |

La vista enlaza propiedades y comandos del ViewModel. El ViewModel depende del contrato de preferencias y recibe una acción para aplicar el tema. App compone ambos al arrancar. La navegación alterna entre Inicio y Preferencias. Los archivos RESX contienen las cadenas, con español como idioma de reserva. Los diccionarios WPF exponen las mismas claves en ambos temas.

El almacén escribe un temporal en el mismo directorio, vacía el flujo y reemplaza el JSON. Las instancias concurrentes guardan instantáneas completas y prevalece la última escritura que tenga éxito. Un fallo de guardado deja la selección anterior activa y muestra un mensaje. Un fallo de lectura usa valores por defecto y conserva el archivo para diagnóstico.
