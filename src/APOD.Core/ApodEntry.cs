using System;

namespace APOD.Core
{
    /// <summary>
    /// APOD de un día tal como la devuelve el listado de la API: fecha, título y URL de su página.
    /// </summary>
    public record ApodEntry(DateTime Date, string Title, string Link);
}
