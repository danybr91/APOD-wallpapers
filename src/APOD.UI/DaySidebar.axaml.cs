using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using APOD.Core;

namespace APOD.UI
{
    /// <summary>
    /// Lista de todos los días de APOD (de hoy hacia atrás) con su título y enlace. Solo se piden a la API
    /// los días que están en pantalla, en una consulta por tanda, cuando el desplazamiento se detiene.
    /// Mientras está oculto no se crea ninguna fila, así que no se pide nada hasta que se abre.
    /// Con texto en el buscador (desde SEARCH_MIN_CHARS caracteres, o con Intro) muestra los resultados de la
    /// búsqueda, que se piden por páginas al desplazarse.
    /// </summary>
    public partial class DaySidebar : UserControl
    {
        // Espera tras desplazar o redimensionar antes de pedir los días visibles.
        private static readonly TimeSpan LoadDelay = TimeSpan.FromMilliseconds(250);
        // Espera tras dejar de escribir en el buscador antes de lanzar la búsqueda.
        private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(400);
        // Caracteres mínimos para buscar mientras se escribe; con menos hay que pulsar Intro.
        private const int SEARCH_MIN_CHARS = 3;
        // Resultados por página de búsqueda; de sobra para llenar la lista.
        private const int SEARCH_PAGE_SIZE = 30;
        // Se pide la siguiente página cuando aparece en pantalla uno de los últimos resultados.
        private const int SEARCH_PREFETCH = 5;

        private readonly List<ApodDayItem> _items;
        private readonly ObservableCollection<ApodDayItem> _results = new();
        private readonly DispatcherTimer _loadTimer;
        private readonly DispatcherTimer _searchTimer;
        private readonly HttpClient _client = new();
        private bool _isSelecting;
        // Día que se está viendo en la ventana principal, para marcarlo también entre los resultados.
        private DateTime? _selectedDate;

        // Búsqueda en curso; null muestra la lista de todos los días.
        private string _query;
        private int _searchPage;
        private int _searchTotalPages;
        private bool _searchLoading;
        private CancellationTokenSource _searchCts;

        // Se lanza al elegir un día en la lista (no cuando se selecciona desde SelectDate).
        public event EventHandler<DateTime> DateSelected;

        public ApodService Service { get; set; }

        public DaySidebar()
        {
            AvaloniaXamlLoader.Load(this);
            DayList = this.FindControl<ListBox>("DayList");
            SearchBox = this.FindControl<TextBox>("SearchBox");
            SearchStatus = this.FindControl<TextBlock>("SearchStatus");

            int count = (DateTime.Today - ApodService.APOD_MIN_DATE).Days + 1;
            _items = Enumerable.Range(0, count).Select(i => new ApodDayItem(DateTime.Today.AddDays(-i))).ToList();
            DayList.ItemsSource = _items;

            _loadTimer = new DispatcherTimer { Interval = LoadDelay };
            _loadTimer.Tick += (_, _) =>
            {
                _loadTimer.Stop();
                LoadVisible();
            };
            _searchTimer = new DispatcherTimer { Interval = SearchDelay };
            _searchTimer.Tick += (_, _) =>
            {
                _searchTimer.Stop();
                string text = SearchBox.Text?.Trim() ?? "";
                if (text.Length >= SEARCH_MIN_CHARS)
                {
                    StartSearch(text);
                }
                else
                {
                    // Texto demasiado corto: se vuelve a la lista de días y se avisa si hay algo escrito.
                    StartSearch(null);
                    if (text.Length > 0)
                        ShowSearchStatus($"Escribe al menos {SEARCH_MIN_CHARS} caracteres o pulsa Intro para buscar");
                }
            };
            SearchBox.TextChanged += (_, _) =>
            {
                _searchTimer.Stop();
                _searchTimer.Start();
            };
            SearchBox.KeyDown += (_, e) =>
            {
                // Intro busca al momento, aunque el texto sea más corto que el mínimo.
                if (e.Key == Key.Enter)
                {
                    _searchTimer.Stop();
                    StartSearch(SearchBox.Text?.Trim());
                    e.Handled = true;
                }
            };

            DayList.ContainerPrepared += DayList_ContainerPrepared;
            DayList.SizeChanged += (_, _) => ScheduleLoad();
            DayList.SelectionChanged += DayList_SelectionChanged;
            DetachedFromVisualTree += (_, _) =>
            {
                _searchCts?.Cancel();
                _client.Dispose();
            };
        }

        /// <summary>
        /// Marca y muestra en la lista el día que se está viendo en la ventana principal.
        /// </summary>
        public void SelectDate(DateTime date)
        {
            _selectedDate = date.Date;
            if (_query != null)
            {
                SelectInResults();
                return;
            }

            int index = (DateTime.Today - date.Date).Days;
            if (index < 0 || index >= _items.Count) return;

            _isSelecting = true;
            DayList.SelectedIndex = index;
            _isSelecting = false;
            // Oculto no hay nada que desplazar; se hace al abrirlo (OnPropertyChanged).
            if (IsVisible)
                DayList.ScrollIntoView(index);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsVisibleProperty && IsVisible)
            {
                // Tras la primera medida al abrirlo: se va al día seleccionado y se cargan los visibles.
                Dispatcher.UIThread.Post(() =>
                {
                    if (DayList.SelectedIndex >= 0)
                        DayList.ScrollIntoView(DayList.SelectedIndex);
                    ScheduleLoad();
                }, DispatcherPriority.Loaded);
            }
        }

        private void ScheduleLoad()
        {
            _loadTimer.Stop();
            _loadTimer.Start();
        }

        private void DayList_ContainerPrepared(object sender, ContainerPreparedEventArgs e)
        {
            if (_query == null)
                ScheduleLoad();
            else if (e.Index >= _results.Count - SEARCH_PREFETCH)
                LoadNextSearchPage();
        }

        private async void LoadVisible()
        {
            if (Service == null || !IsVisible || _query != null) return;

            var pending = DayList.GetRealizedContainers()
                .Select(c => DayList.IndexFromContainer(c))
                .Where(i => i >= 0 && i < _items.Count && !_items[i].Requested)
                .Select(i => _items[i])
                .ToList();
            if (pending.Count == 0) return;

            DateTime from = pending.Min(i => i.Date);
            DateTime to = pending.Max(i => i.Date);
            if ((to - from).Days + 1 > ApodService.MAX_ENTRIES_PER_REQUEST)
            {
                // No debería pasar con la lista virtualizada; se piden los más recientes y el resto en la siguiente tanda.
                from = to.AddDays(1 - ApodService.MAX_ENTRIES_PER_REQUEST);
                pending = pending.Where(i => i.Date >= from).ToList();
                ScheduleLoad();
            }
            foreach (var item in pending)
                item.Requested = true;

            try
            {
                var entries = (await Service.GetAPODEntries(_client, from, to)).ToDictionary(e => e.Date);
                foreach (var item in pending)
                    item.SetEntry(entries.GetValueOrDefault(item.Date));
            }
            catch (Exception)
            {
                // Se dejan como no pedidos para reintentarlo al volver a desplazar.
                foreach (var item in pending)
                    item.SetError();
            }
        }

        private void StartSearch(string text)
        {
            if (string.IsNullOrEmpty(text))
                text = null;
            if (text == _query) return;

            _searchCts?.Cancel();
            _query = text;
            _searchLoading = false;

            if (_query == null)
            {
                // Vuelta a la lista de todos los días, en el día que se está viendo.
                SearchStatus.IsVisible = false;
                _isSelecting = true;
                DayList.ItemsSource = _items;
                _isSelecting = false;
                if (_selectedDate.HasValue)
                    SelectDate(_selectedDate.Value);
                ScheduleLoad();
                return;
            }

            _searchCts = new CancellationTokenSource();
            _searchPage = 0;
            _searchTotalPages = 1;
            _isSelecting = true;
            _results.Clear();
            DayList.ItemsSource = _results;
            _isSelecting = false;
            LoadNextSearchPage();
        }

        private async void LoadNextSearchPage()
        {
            if (Service == null || _query == null || _searchLoading || _searchPage >= _searchTotalPages) return;

            CancellationToken token = _searchCts.Token;
            _searchLoading = true;
            if (_results.Count == 0)
                ShowSearchStatus("Buscando...");

            try
            {
                var page = await Service.SearchAPODEntries(_client, _query, _searchPage + 1, SEARCH_PAGE_SIZE, token: token);
                token.ThrowIfCancellationRequested();

                _searchPage++;
                _searchTotalPages = page.TotalPages;
                // Una APOD con varias entradas en la API podría repetirse entre páginas.
                var dates = _results.Select(i => i.Date).ToHashSet();
                foreach (var entry in page.Entries.Where(e => dates.Add(e.Date)))
                    _results.Add(new ApodDayItem(entry));

                ShowSearchStatus(page.Total switch
                {
                    0 => "Sin resultados",
                    1 => "1 resultado",
                    _ => $"{page.Total} resultados"
                });
                SelectInResults();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                ShowSearchStatus("ERROR: " + e.Message);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    _searchLoading = false;
            }
        }

        // Marca el día que se está viendo si está entre los resultados cargados.
        private void SelectInResults()
        {
            var item = _selectedDate.HasValue ? _results.FirstOrDefault(i => i.Date == _selectedDate.Value) : null;
            _isSelecting = true;
            DayList.SelectedItem = item;
            _isSelecting = false;
        }

        private void ShowSearchStatus(string message)
        {
            SearchStatus.Text = message;
            SearchStatus.IsVisible = true;
        }

        private void DayList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSelecting) return;
            if (DayList.SelectedItem is ApodDayItem item)
                DateSelected?.Invoke(this, item.Date);
        }
    }
}
