using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using APOD.Core;

namespace APOD.UI
{
    /// <summary>
    /// Lista de todos los días de APOD (de hoy hacia atrás) con su título y enlace. Solo se piden a la API
    /// los días que están en pantalla, en una consulta por tanda, cuando el desplazamiento se detiene.
    /// </summary>
    public partial class DaySidebar : UserControl
    {
        // Espera tras desplazar o redimensionar antes de pedir los días visibles.
        private static readonly TimeSpan LoadDelay = TimeSpan.FromMilliseconds(250);

        private readonly List<ApodDayItem> _items;
        private readonly DispatcherTimer _loadTimer;
        private readonly HttpClient _client = new();
        private bool _isSelecting;

        // Se lanza al elegir un día en la lista (no cuando se selecciona desde SelectDate).
        public event EventHandler<DateTime> DateSelected;

        public ApodService Service { get; set; }

        public DaySidebar()
        {
            AvaloniaXamlLoader.Load(this);
            DayList = this.FindControl<ListBox>("DayList");

            int count = (DateTime.Today - ApodService.APOD_MIN_DATE).Days + 1;
            _items = Enumerable.Range(0, count).Select(i => new ApodDayItem(DateTime.Today.AddDays(-i))).ToList();
            DayList.ItemsSource = _items;

            _loadTimer = new DispatcherTimer { Interval = LoadDelay };
            _loadTimer.Tick += (_, _) =>
            {
                _loadTimer.Stop();
                LoadVisible();
            };
            DayList.ContainerPrepared += (_, _) => ScheduleLoad();
            DayList.SizeChanged += (_, _) => ScheduleLoad();
            DayList.SelectionChanged += DayList_SelectionChanged;
            DetachedFromVisualTree += (_, _) => _client.Dispose();
        }

        /// <summary>
        /// Marca y muestra en la lista el día que se está viendo en la ventana principal.
        /// </summary>
        public void SelectDate(DateTime date)
        {
            int index = (DateTime.Today - date.Date).Days;
            if (index < 0 || index >= _items.Count) return;

            _isSelecting = true;
            DayList.SelectedIndex = index;
            _isSelecting = false;
            DayList.ScrollIntoView(index);
        }

        private void ScheduleLoad()
        {
            _loadTimer.Stop();
            _loadTimer.Start();
        }

        private async void LoadVisible()
        {
            if (Service == null) return;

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

        private void DayList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSelecting) return;
            if (DayList.SelectedItem is ApodDayItem item)
                DateSelected?.Invoke(this, item.Date);
        }
    }
}
