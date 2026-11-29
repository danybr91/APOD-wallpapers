using System;
using System.ComponentModel;
using APOD.Core;

namespace APOD.UI
{
    /// <summary>
    /// Un día de la lista del sidebar. Empieza sin datos y se rellena cuando entra en pantalla.
    /// </summary>
    public class ApodDayItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public DateTime Date { get; }
        public string DateText => Date.ToString("dd/MM/yyyy");
        public string Title { get; private set; } = "Cargando...";
        public Uri Link { get; private set; }
        public bool HasEntry => Link != null;

        // Ya se ha pedido a la API (con o sin respuesta todavía); evita pedirlo dos veces.
        internal bool Requested { get; set; }

        public ApodDayItem(DateTime date)
        {
            Date = date;
        }

        // Elemento ya cargado, p. ej. un resultado de búsqueda.
        public ApodDayItem(ApodEntry entry) : this(entry.Date)
        {
            Requested = true;
            SetEntry(entry);
        }

        internal void SetEntry(ApodEntry entry)
        {
            if (entry != null && Uri.TryCreate(entry.Link, UriKind.Absolute, out Uri link))
            {
                Title = entry.Title;
                Link = link;
            }
            else
            {
                Title = "Sin APOD este día";
                Link = null;
            }
            Notify(nameof(Title));
            Notify(nameof(Link));
            Notify(nameof(HasEntry));
        }

        internal void SetError()
        {
            Title = "No se pudo cargar";
            Requested = false;
            Notify(nameof(Title));
        }

        private void Notify(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}
