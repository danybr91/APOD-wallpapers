# APOD Wallpapers

> [!NOTE]
> **Desarrollo asistido por IA:** en el desarrollo de esta aplicación se han utilizado herramientas de inteligencia artificial como apoyo. Peso estimado de cada autor por área:

| Área | Daniel Belén Del Río | Claude Opus 5.5 |
|------|-----:|-----:|
| Requisitos e ideas de producto | 95 % | 5 % |
| Diagnóstico de problemas | 65 % | 35 % |
| Decisiones de diseño | 80 % | 20 % |
| Código escrito | 65 % | 35 % |
| Pruebas y detección de fallos | 75 % | 25 % |
| Control del proceso (plan, commits, alcance) | 95 % | 5 % |

![](docs/sample.png)
Aplicación de ejemplo en .NET multiplataforma que descarga la imagen del día de la APOD y da opción de establecerla como fondo de pantalla sin necesidad de navegador. Tiene versión UI o versión de consola, por lo que puede usarse para crear una tarea programada.

## Lista de días

A la izquierda de la ventana hay una lista con todos los días de APOD, del más reciente al primero (16/06/1995), con el título de cada imagen y un enlace a su página en la web. Al pulsar un día se carga en la ventana principal, y al cambiar de día con las flechas o el selector de fecha la lista se desplaza hasta él.

Solo se descargan los títulos de los días que caben en pantalla: al desplazarse, se piden los nuevos días visibles en una única consulta. Los días en los que no se publicó APOD (frecuentes en los primeros meses) aparecen como *Sin APOD este día*.

El botón de menú (arriba a la izquierda) muestra u oculta la lista.

### Listar el archivo desde la consola

La versión de consola puede listar el archivo con `--list [<desde> [<hasta>]]` (fechas en formato `aammdd`, ambas incluidas). Sin `<hasta>` llega hasta hoy y sin fechas lista los últimos 30 días. Escribe una línea por día, de la más reciente a la más antigua, con la fecha (`aaaa-mm-dd`), el título y el enlace separados por tabuladores, para poder encadenarla con otras órdenes:

```
apodc --list 261101 261103
apodc --list 260101 | grep -i nebula | cut -f1,3
```

Los mensajes de progreso y de error van a la salida de errores, así que no se mezclan con el listado.

## Ajustes

Desde el botón de ajustes (el engranaje a la izquierda de **Descargar**) se puede elegir la carpeta donde se guardan las imágenes descargadas. Si se deja vacía (por defecto), la aplicación pregunta dónde guardar cada imagen.

Los ajustes se guardan en un archivo `settings.json`, que se busca en este orden:

1. El directorio de trabajo desde el que se abre la aplicación. En Windows se puede elegir con el campo **Iniciar en** de un acceso directo.
2. La carpeta donde está el ejecutable.
3. La carpeta de configuración del usuario:

| Sistema | Ruta |
|---------|------|
| Linux   | `$XDG_CONFIG_HOME/APOD Wallpapers/settings.json` (por defecto `~/.config/APOD Wallpapers/settings.json`) |
| macOS   | `~/.config/APOD Wallpapers/settings.json` |
| Windows | `%APPDATA%\APOD Wallpapers\settings.json` |

Los cambios se guardan en el archivo del que se cargaron; si no existe ninguno, se crea en la carpeta de configuración del usuario.

El botón **Editar JSON** del panel abre ese archivo con la aplicación predeterminada del sistema para los `.json` (si aún no existe, lo crea antes). Los cambios hechos así se aplican en la siguiente descarga, sin reiniciar la aplicación.
