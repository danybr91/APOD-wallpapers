using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using APOD.Core;
using HtmlAgilityPack;

namespace APOD.Console
{
    class Program
    {
        // Días que lista --list si no se indica fecha de inicio.
        private const int DEFAULT_LIST_DAYS = 30;

        static int Main(string[] args)
        {
            var logger = new ConsoleLogger();
            var service = new ApodService(logger);

            try
            {
                (string to_file, bool set_wallpaper, DateTime? date, (DateTime from, DateTime to)? list, string search) = ParseArguments(service, args);

                if (search != null)
                {
                    using var search_client = new HttpClient();
                    SearchAsync(service, logger, search_client, search).GetAwaiter().GetResult();
                    return 0;
                }

                if (list.HasValue)
                {
                    using var list_client = new HttpClient();
                    ListAsync(service, logger, list_client, list.Value.from, list.Value.to).GetAwaiter().GetResult();
                    return 0;
                }

                // En la versión de consola no existe interfaz gráfica.
                // Sin argumentos accionables se muestra la ayuda.
                if (to_file == null)
                {
                    logger.Line(BuildHelp());
                    return 0;
                }

                using (var client = new HttpClient())
                {
                    DownloadAndSaveAsync(service, logger, client, date, to_file, set_wallpaper).GetAwaiter().GetResult();
                }
            }
            catch (ArgumentException e)
            {
                logger.Error(e.Message);
                logger.Line(BuildHelp());
                return 1;
            }
            catch (Exception e)
            {
                logger.Error(e.Message);
                return 1;
            }
            return 0;
        }

        private static (string to_file, bool set_wallpaper, DateTime? date, (DateTime from, DateTime to)? list, string search) ParseArguments(ApodService service, string[] args)
        {
            string to_file = null;
            bool set_wallpaper = false;
            DateTime? date = null;
            (DateTime from, DateTime to)? list = null;
            string search = null;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLower())
                {
                    case "--set-wallpaper":
                        set_wallpaper = true;
                        break;
                    case "--to-file":
                        // Get next
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        {
                            i = i + 1;
                            string path = args[i];
                            if (service.IsValidFilePath(path))
                            {
                                to_file = path;
                                break;
                            }
                            throw new ArgumentException("Parámetro no válido");
                        }
                        // Sin valor: directorio por defecto
                        to_file = ApodService.DefaultDownloadDir;
                        break;
                    case "--date":
                        // Get next
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        {
                            i = i + 1;
                            DateTime? parsed = service.ParseAPODDate(args[i]);
                            if (parsed.HasValue && service.IsValidAPODDate(parsed.Value))
                            {
                                date = parsed;
                                break;
                            }
                            throw new ArgumentException(
                                $"Fecha '{args[i]}' no válida o fuera del rango de APOD (desde {ApodService.APOD_MIN_DATE:dd/MM/yyyy} hasta hoy). Formato esperado: aammdd (ej. 260814 = 14/08/2026).");
                        }
                        throw new ArgumentException("El parámetro --date requiere un valor en formato aammdd (ej. 260814 = 14/08/2026).");
                    case "--list":
                        // Hasta dos valores opcionales: fecha de inicio y fecha de fin.
                        var bounds = new List<DateTime>();
                        while (bounds.Count < 2 && i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        {
                            i = i + 1;
                            DateTime? parsed = service.ParseAPODDate(args[i]);
                            if (!parsed.HasValue || !service.IsValidAPODDate(parsed.Value))
                            {
                                throw new ArgumentException(
                                    $"Fecha '{args[i]}' no válida o fuera del rango de APOD (desde {ApodService.APOD_MIN_DATE:dd/MM/yyyy} hasta hoy). Formato esperado: aammdd (ej. 260814 = 14/08/2026).");
                            }
                            bounds.Add(parsed.Value);
                        }
                        DateTime list_to = bounds.Count == 2 ? bounds[1] : DateTime.Today;
                        DateTime list_from = bounds.Count >= 1 ? bounds[0] : list_to.AddDays(1 - DEFAULT_LIST_DAYS);
                        if (list_from > list_to)
                        {
                            throw new ArgumentException($"La fecha de inicio de --list ({list_from:dd/MM/yyyy}) es posterior a la de fin ({list_to:dd/MM/yyyy}).");
                        }
                        list = (list_from, list_to);
                        break;
                    case "--search":
                        // Get next
                        if (i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith("-"))
                        {
                            i = i + 1;
                            search = args[i].Trim();
                            break;
                        }
                        throw new ArgumentException("El parámetro --search requiere un texto (entre comillas si tiene espacios).");
                    case "--help":
                    case "-h":
                        return (null, set_wallpaper, date, null, null);
                    default:
                        throw new ArgumentException($"Parámetro '{args[i]}' no reconocido");
                }
            }

            // --list y --search solo consultan el archivo; no descargan ni cambian el fondo.
            if (list.HasValue && search != null)
            {
                throw new ArgumentException("--list y --search no se pueden combinar.");
            }
            if ((list.HasValue || search != null) && (to_file != null || set_wallpaper || date.HasValue))
            {
                throw new ArgumentException($"{(list.HasValue ? "--list" : "--search")} no se puede combinar con --to-file, --set-wallpaper ni --date.");
            }

            if ((set_wallpaper || date.HasValue) && to_file == null)
            {
                to_file = ApodService.DefaultDownloadDir;
            }

            return (to_file, set_wallpaper, date, list, search);
        }

        private static string BuildHelp()
        {
            return $"APOD Wallpapers {Util.GetVersion()}:" + Environment.NewLine +
                "\tDescarga la imagen del día de Astronomy Picture of the Day y, si se indica, la establece como fondo de pantalla." + Environment.NewLine +
                "Opciones:" + Environment.NewLine +
                "-h, --help\t\tMostrar ayuda" + Environment.NewLine +
                "--to-file [<ruta>]\tGuarda la imagen en <ruta>. Si <ruta> es un directorio, guarda la" + Environment.NewLine +
                "\t\t\timagen en ese directorio con el nombre que le da la web. Sin <ruta> usa el" + Environment.NewLine +
                $"\t\t\tdirectorio por defecto ({ApodService.DefaultDownloadDir})." + Environment.NewLine +
                "--set-wallpaper\t\tEstablece la imagen como fondo de pantalla tras descargarla." + Environment.NewLine +
                "--date <aammdd>\t\tDescarga la imagen de la fecha indicada (formato aammdd, ej. 260814 =" + Environment.NewLine +
                $"\t\t\t14/08/2026). Rango válido: desde {ApodService.APOD_MIN_DATE:dd/MM/yyyy} hasta hoy." + Environment.NewLine +
                "--list [<desde> [<hasta>]]" + Environment.NewLine +
                "\t\t\tLista la fecha (aaaa-mm-dd), el título y el enlace de cada APOD entre <desde>" + Environment.NewLine +
                "\t\t\ty <hasta>, una por línea y separados por tabuladores. Fechas en formato" + Environment.NewLine +
                $"\t\t\taammdd y ambas incluidas; de la más reciente a la más antigua. Sin <hasta>" + Environment.NewLine +
                $"\t\t\tllega hasta hoy; sin fechas lista los últimos {DEFAULT_LIST_DAYS} días. No descarga nada" + Environment.NewLine +
                "\t\t\tni se combina con las demás opciones." + Environment.NewLine +
                "--search <texto>\tBusca <texto> en el título y la descripción de todo el archivo y lista los" + Environment.NewLine +
                "\t\t\tresultados con el mismo formato que --list, del más reciente al más antiguo." + Environment.NewLine +
                "\t\t\tNo descarga nada ni se combina con las demás opciones." + Environment.NewLine +
                Environment.NewLine + "Sin argumentos se abre la interfaz gráfica. Cualquiera de las opciones anteriores ejecuta la" + Environment.NewLine +
                $"versión de consola. --set-wallpaper y --date implican --to-file sin valor (guarda en {ApodService.DefaultDownloadDir})" + Environment.NewLine +
                "a no ser que se indique un --to-file explícito.";
        }

        // Escribe una línea por APOD (fecha aaaa-mm-dd, título y enlace separados por tabuladores) en la salida estándar,
        // de la más reciente a la más antigua. La API admite un número limitado de días por consulta,
        // así que los rangos largos se piden en tandas, empezando por el final.
        private static async Task ListAsync(ApodService service, ConsoleLogger logger, HttpClient client, DateTime from, DateTime to)
        {
            logger.Info($"Consultando el archivo de APOD del {from:dd/MM/yyyy} al {to:dd/MM/yyyy}...");
            for (DateTime chunk_end = to; chunk_end >= from; )
            {
                DateTime chunk_start = chunk_end.AddDays(1 - ApodService.MAX_ENTRIES_PER_REQUEST);
                if (chunk_start < from) chunk_start = from;

                var entries = await service.GetAPODEntries(client, chunk_start, chunk_end);
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    WriteEntry(logger, entries[i]);
                }
                chunk_end = chunk_start.AddDays(-1);
            }
        }

        // Escribe los resultados de la búsqueda con el formato de --list, pidiendo todas las páginas.
        private static async Task SearchAsync(ApodService service, ConsoleLogger logger, HttpClient client, string query)
        {
            logger.Info($"Buscando '{query}' en el archivo de APOD...");
            var seen = new HashSet<DateTime>();
            int total_pages = 1;
            for (int page = 1; page <= total_pages; page++)
            {
                var result = await service.SearchAPODEntries(client, query, page);
                if (page == 1)
                {
                    logger.Info($"{result.Total} resultados");
                }
                total_pages = result.TotalPages;
                foreach (var entry in result.Entries)
                {
                    if (seen.Add(entry.Date))
                    {
                        WriteEntry(logger, entry);
                    }
                }
            }
        }

        private static void WriteEntry(ConsoleLogger logger, ApodEntry entry)
        {
            // Sin tabuladores ni saltos de línea en el título para no romper las columnas.
            string title = Regex.Replace(entry.Title, @"\s+", " ");
            logger.Line($"{entry.Date:yyyy-MM-dd}\t{title}\t{entry.Link}");
        }

        private static async Task DownloadAndSaveAsync(ApodService service, ConsoleLogger logger, HttpClient client, DateTime? date, string to_file, bool set_wallpaper)
        {
            logger.Info("APOD wallpaper downloader started...");
            string doc_url = date.HasValue ? await service.GetAPODPageURL(client, date.Value) : service.GetAPODMainPageURL();
            logger.Info($"Conectando con '{doc_url}' para determinar la imagen del día");

            HtmlDocument page = await service.GetHTMLDocument(client, doc_url);
            if (!service.HasImage(page))
            {
                throw new Exception($"La APOD de esa fecha no es una imagen (puede ser un vídeo). Puedes verla en '{doc_url}'");
            }
            string image_url = service.GetImageURLFromAPOD(page);
            if (!ApodService.IsValidURL(image_url))
            {
                throw new Exception($"La URL de la imagen '{image_url}' no es válida");
            }

            logger.Info($"Conectando con '{image_url}' para descargar la imagen del día");
            logger.Info("Comenzando la descarga de la imagen del día...");
            byte[] image_bytes = await service.DownloadImageParallelToBytes(client, image_url);
            string file_path = to_file;
            if (Directory.Exists(file_path))
            {
                string file_name = service.GetImagefileNameFromURL(image_url);
                file_path = Path.Combine(file_path, file_name);
            }

            if (!service.IsValidFilePath(file_path))
            {
                throw new Exception($"La ruta de descarga '{file_path}' no es válida");
            }

            logger.Info($"Guardando la imagen del día en '{file_path}'");
            File.WriteAllBytes(file_path, image_bytes);
            if (!service.CheckFileAccess(file_path, FileMode.Open, FileAccess.Read) || !service.IsImageFile(file_path))
            {
                throw new Exception($"El archivo '{file_path}' no es una imagen válida.");
            }

            if (set_wallpaper)
            {
                logger.Info($"Cambiando el wallpaper por '{file_path}'");
                await service.SetWallpaperAsync(file_path);
            }
        }
    }
}