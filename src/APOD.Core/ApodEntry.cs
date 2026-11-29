using System;
using System.Collections.Generic;

namespace APOD.Core
{
    /// <summary>
    /// APOD de un día tal como la devuelve el listado de la API: fecha, título y URL de su página.
    /// </summary>
    public record ApodEntry(DateTime Date, string Title, string Link);

    /// <summary>
    /// Una página de resultados de búsqueda y el total de resultados y de páginas que indica la API.
    /// </summary>
    public record ApodSearchPage(IReadOnlyList<ApodEntry> Entries, int Total, int TotalPages);
}
