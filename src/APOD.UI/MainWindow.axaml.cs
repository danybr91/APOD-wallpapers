using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using HtmlAgilityPack;
using Avalonia.Platform.Storage;
using APOD.Core;

namespace APOD.UI
{
    public partial class MainWindow : Window
    {
        private string file_name;
        private Bitmap image;
        private string fullResUrl;
        private bool _hasImage;
        private DateTime _currentDate = DateTime.Today;
        private bool _isSettingDate;
        private CancellationTokenSource _loadCts;
        private readonly ApodService _service;

        public MainWindow(ApodService service, UiLogger logger)
        {
            _service = service;
            InitializeComponent();
            DaySidebar.Service = service;
            DaySidebar.DateSelected += (_, date) => LoadByDate(date);
            // Enruta los logs de ApodService a la barra de estado de la ventana.
            logger.StatusWriter = SetStatus;
            // Descarga la imagen inicial al abrir la ventana
            DownloadTodayImage();
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
            // Añade esta línea para inicializar el control StatusText
            StatusText = this.FindControl<TextBlock>("StatusText");
            PreviewImage = this.FindControl<Image>("PreviewImage");
            LoadingOverlay = this.FindControl<Border>("LoadingOverlay");
            TitleText = this.FindControl<TextBlock>("TitleText");
            InfoText = this.FindControl<TextBlock>("InfoText");
            DownloadButton = this.FindControl<Button>("DownloadButton");
            SetWallpaperButton = this.FindControl<Button>("SetWallpaperButton");
            SettingsButton = this.FindControl<Button>("SettingsButton");
            SidebarButton = this.FindControl<Button>("SidebarButton");
            DaySidebar = this.FindControl<DaySidebar>("DaySidebar");
            DatePicker = this.FindControl<DatePicker>("DatePicker");
            PrevDayButton = this.FindControl<Button>("PrevDayButton");
            NextDayButton = this.FindControl<Button>("NextDayButton");
            TodayButton = this.FindControl<Button>("TodayButton");
            MoreInfoLink = this.FindControl<HyperlinkButton>("MoreInfoLink");
            NotImageNotice = this.FindControl<Border>("NotImageNotice");
            NotImageLink = this.FindControl<HyperlinkButton>("NotImageLink");
            TitleSkeleton = this.FindControl<Border>("TitleSkeleton");
            InfoSkeleton = this.FindControl<StackPanel>("InfoSkeleton");

            DatePicker.MinYear = new DateTimeOffset(ApodService.APOD_MIN_DATE);
            DatePicker.MaxYear = new DateTimeOffset(DateTime.Today);
            _isSettingDate = true;
            DatePicker.SelectedDate = new DateTimeOffset(DateTime.Today);
            _isSettingDate = false;

            DatePicker.TemplateApplied += (_, e) =>
            {
                if (e.NameScope.Find("PART_Popup") is Popup popup)
                    popup.HorizontalOffset = 64;

                if (e.NameScope.Find("PART_ButtonContentGrid") is Grid grid)
                {
                    grid.ColumnDefinitions[0].Width = new GridLength(40, GridUnitType.Pixel);
                    grid.ColumnDefinitions[2].Width = new GridLength(40, GridUnitType.Pixel);
                    grid.ColumnDefinitions[4].Width = new GridLength(58, GridUnitType.Pixel);
                }
            };
        }
        
        private void SetStatus(string message)
        {
            StatusText.Text = message;
        }

        private void WriteInfo(string info)
        {
            SetStatus(info);
        }

        private void WriteError(string error)
        {
            SetStatus($"ERROR: {error}");
        }

        private static bool IsMonthFirst =>
            CultureInfo.CurrentCulture.DateTimeFormat.MonthDayPattern
                .StartsWith("M", StringComparison.OrdinalIgnoreCase);

        private void SetDescriptionFromHtml(TextBlock textBlock, HtmlNode htmlNode)
        {
            var inlines = new InlineCollection();

            foreach (var node in htmlNode.ChildNodes)
            {
                if (node.Name == "#text")
                {
                    string text = CleanText(node);
                    if (node == htmlNode.FirstChild) text = text.TrimStart();
                    if (node == htmlNode.LastChild) text = text.TrimEnd();
                    if (text.Length > 0) inlines.Add(new Run(text));
                }
                else if (node.Name == "b" || node.Name == "strong")
                {
                    inlines.Add(new Run { Text = CleanText(node), FontWeight = FontWeight.Bold });
                }
                else if (node.Name == "i" || node.Name == "em")
                {
                    inlines.Add(new Run { Text = CleanText(node), FontStyle = FontStyle.Italic });
                }
                else if (node.Name == "br")
                {
                    inlines.Add(new LineBreak());
                }
                else if (node.Name == "a")
                {
                    Inline inline = CreateLinkInline(node);
                    if (inline != null) inlines.Add(inline);
                }
            }

            textBlock.Text = null;
            textBlock.Inlines = inlines;
        }

        // Decodifica entidades (&#8217;...) y colapsa la indentación del HTML en espacios simples.
        private static string CleanText(HtmlNode node)
        {
            return Regex.Replace(HtmlEntity.DeEntitize(node.InnerText), @"\s+", " ");
        }

        private Inline CreateLinkInline(HtmlNode node)
        {
            string href = HtmlEntity.DeEntitize(node.GetAttributeValue("href", ""));
            string text = CleanText(node);
            if (string.IsNullOrWhiteSpace(text)) return null;

            Uri uri = null;
            if (!Uri.TryCreate(href, UriKind.Absolute, out uri))
            {
                Uri.TryCreate(new Uri(ApodService.APOD_URL_BASE), href, out uri);
            }
            if (uri == null) return new Run(text);

            var link = new HyperlinkButton
            {
                Content = text,
                NavigateUri = uri,
                Classes = { "link" }
            };
            ToolTip.SetTip(link, uri);
            return new InlineUIContainer(link)
            {
                BaselineAlignment = BaselineAlignment.Bottom
            };
        }
        
        private void DownloadTodayImage()
        {
            LoadByDate(DateTime.Today);
        }

        private void UpdateControls(bool loading)
        {
            LoadingOverlay.IsVisible = loading;
            DownloadButton.IsEnabled = !loading && _hasImage;
            SetWallpaperButton.IsEnabled = !loading && _hasImage;
            DatePicker.IsEnabled = !loading;
            PrevDayButton.IsEnabled = !loading && _currentDate > ApodService.APOD_MIN_DATE;
            NextDayButton.IsEnabled = !loading && _currentDate < DateTime.Today;
            TodayButton.IsEnabled = !loading && _currentDate != DateTime.Today;
        }

        // Muestra las barras animadas en lugar del título y la descripción mientras se cargan.
        private void SetTextLoading(bool loading)
        {
            TitleSkeleton.IsVisible = loading;
            InfoSkeleton.IsVisible = loading;
        }

        private async void LoadByDate(DateTime date)
        {
            if (date < ApodService.APOD_MIN_DATE || date > DateTime.Today)
            {
                WriteError("Fecha fuera del rango de APOD (del 16/06/1995 a hoy).");
                return;
            }

            _loadCts?.Cancel();
            _loadCts = new CancellationTokenSource();
            CancellationToken token = _loadCts.Token;

            _currentDate = date;
            _isSettingDate = true;
            DatePicker.SelectedDate = new DateTimeOffset(date);
            _isSettingDate = false;
            DaySidebar.SelectDate(date);
            MoreInfoLink.NavigateUri = null;

            _hasImage = false;
            fullResUrl = null;
            UpdateControls(true);
            PreviewImage.Source = null;
            PreviewImage.IsVisible = true;
            NotImageNotice.IsVisible = false;
            TitleText.Text = "";
            InfoText.Text = "";
            SetTextLoading(true);
            WriteInfo($"Descargando contenido del {date:dd/MM/yyyy}...");

            try
            {
                using var client = new HttpClient();
                string doc_url = await _service.GetAPODPageURL(client, date, token: token);
                token.ThrowIfCancellationRequested();
                if (!ApodService.IsValidURL(doc_url)) return;
                MoreInfoLink.NavigateUri = new Uri(doc_url);

                HtmlDocument page = await _service.GetHTMLDocument(client, doc_url, token: token);
                token.ThrowIfCancellationRequested();

                SetDescriptionFromHtml(TitleText, _service.GetImageTitleFromAPOD(page));
                SetDescriptionFromHtml(InfoText, _service.GetImageDescriptionFromAPOD(page));
                SetTextLoading(false);

                if (_service.HasImage(page))
                    await LoadImageAsync(client, page, token);
                else
                    ShowNotImageNotice(doc_url);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                WriteError(e.Message);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    SetTextLoading(false);
                    UpdateControls(false);
                }
            }
        }

        private void ShowNotImageNotice(string page_url)
        {
            PreviewImage.IsVisible = false;
            NotImageLink.NavigateUri = new Uri(page_url);
            ToolTip.SetTip(NotImageLink, page_url);
            NotImageNotice.IsVisible = true;
            WriteInfo("El contenido de este día no es una imagen; puedes verlo en la web.");
        }

        private async Task LoadImageAsync(HttpClient client, HtmlDocument page, CancellationToken token)
        {
            string image_url = _service.GetImageURLFromAPOD(page);
            string preview_url = _service.GetImagePreviewURLFromAPOD(page);
            if (!ApodService.IsValidURL(image_url) || !ApodService.IsValidURL(preview_url)) return;

            image = await DownloadBitmap(client, preview_url, token);
            token.ThrowIfCancellationRequested();
            fullResUrl = image_url;
            _hasImage = true;
            file_name = _service.GetImagefileNameFromURL(image_url);
            if (image != null)
            {
                PreviewImage.Source = image;
                WriteInfo("Listo");
            }
        }

        private async Task<Bitmap> DownloadBitmap(HttpClient client, string url, CancellationToken token)
        {
            var bytes = await _service.DownloadImageParallelToBytes(client, url, token: token);
            using var memoryStream = new MemoryStream(bytes, writable: false);
            return new Bitmap(memoryStream);
        }

        private void DatePicker_SelectedDateChanged(object sender, DatePickerSelectedValueChangedEventArgs e)
        {
            if (_isSettingDate) return;
            if (e.NewDate.HasValue)
            {
                LoadByDate(e.NewDate.Value.Date);
            }
        }

        private void PrevDayButton_Click(object sender, RoutedEventArgs e)
        {
            LoadByDate(_currentDate.AddDays(-1));
        }

        private void NextDayButton_Click(object sender, RoutedEventArgs e)
        {
            LoadByDate(_currentDate.AddDays(1));
        }

        private void TodayButton_Click(object sender, RoutedEventArgs e)
        {
            LoadByDate(DateTime.Today);
        }
        
        private async Task<bool> SaveImageAsync()
        {
            if (image == null) return false;

            // Se recargan en cada descarga por si el JSON se ha editado fuera de la aplicación.
            AppSettings settings = AppSettings.Load();
            string settings_error = settings.Validate();
            if (settings_error != null)
            {
                WriteError(settings_error + " Revisa los ajustes.");
                return false;
            }
            string download_dir = settings.DownloadDir?.Trim();
            string path = string.IsNullOrWhiteSpace(download_dir)
                ? await AskSavePathAsync()
                : Path.Combine(download_dir, Path.GetFileName(file_name));
            if (path == null) return false;

            if (string.IsNullOrEmpty(fullResUrl))
            {
                WriteError("No hay imagen de resolución completa para guardar.");
                return false;
            }

            file_name = path;
            UpdateControls(true);
            try
            {
                WriteInfo("Descargando la imagen...");
                using var client = new HttpClient();
                byte[] bytes = await _service.DownloadImageParallelToBytes(client, fullResUrl);
                Directory.CreateDirectory(Path.GetDirectoryName(file_name));
                File.WriteAllBytes(file_name, bytes);
                WriteInfo($"Imagen guardada en {file_name}");
            }
            catch (Exception e)
            {
                WriteError("Error al guardar la imagen: " + e.Message);
            }
            finally
            {
                UpdateControls(false);
            }

            return true;
        }

        // Pregunta dónde guardar la imagen. Devuelve null si se cancela o la ruta no es local.
        private async Task<string> AskSavePathAsync()
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Image",
                SuggestedFileName = Path.GetFileName(file_name),
                SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(ApodService.DefaultDownloadDir),
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Image Files") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png" } }
                }
            });

            if (file == null) return null;

            var path = file.TryGetLocalPath();
            if (path == null)
            {
                WriteError("No se pudo obtener la ruta del archivo.");
            }
            return path;
        }

        private void SidebarButton_Click(object sender, RoutedEventArgs e)
        {
            DaySidebar.IsVisible = !DaySidebar.IsVisible;
        }

        private async void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            await new SettingsDialog(AppSettings.Load()).ShowDialog<bool>(this);
        }

        private async void DownloadButton_Click(object sender, RoutedEventArgs e)
        {
            await SaveImageAsync();
        }

        private async void SetWallpaperButton_Click(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(file_name))
            {
                await SaveImageAsync();
                if (!File.Exists(file_name))
                {
                    WriteError("La imagen no está guardada en el disco.");
                    return;
                }
            }
            UpdateControls(true);
            WriteInfo("Estableciendo el fondo de pantalla...");
            try
            {
                await _service.SetWallpaperAsync(file_name);
                WriteInfo("Fondo de pantalla establecido");
            }
            catch (Exception ex)
            {
                WriteError(ex.Message);
                await new WallpaperErrorDialog(file_name, ex.Message).ShowDialog(this);
            }
            finally
            {
                UpdateControls(false);
            }
        }
    }
}
