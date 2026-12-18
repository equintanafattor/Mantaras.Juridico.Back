namespace Mantaras.Juridico.Api.Exportaciones;

// Columna exportable de un listado. Predeterminada: forma parte del archivo cuando no se envía `columnas`.
internal sealed record ColumnaExportacion<T>(
    string Clave, string Encabezado, bool Predeterminada, Func<T, object?> Valor);

internal sealed record ErrorSeleccionColumnas(string Codigo, string Mensaje);

internal sealed class CatalogoExportacion<T>
{
    private const int LargoMaximoClaveEnMensaje = 60;

    public CatalogoExportacion(params ColumnaExportacion<T>[] columnas)
    {
        if (columnas.Select(columna => columna.Clave).Distinct(StringComparer.Ordinal).Count() != columnas.Length)
        {
            throw new ArgumentException("Las claves del catálogo deben ser únicas.", nameof(columnas));
        }

        Columnas = columnas;
    }

    public IReadOnlyList<ColumnaExportacion<T>> Columnas { get; }

    // pedidas null: no se envió `columnas` y se usan las predeterminadas (el archivo de siempre).
    // Con `columnas`: solo las pedidas, en el orden del catálogo, sin duplicados.
    // Las claves distinguen mayúsculas y minúsculas. Los valores vacíos no cuentan como clave.
    public ErrorSeleccionColumnas? Seleccionar(
        IReadOnlyCollection<string?>? pedidas, out IReadOnlyList<ColumnaExportacion<T>> seleccion)
    {
        seleccion = [];
        if (pedidas is null)
        {
            seleccion = Columnas.Where(columna => columna.Predeterminada).ToArray();
            return null;
        }

        var claves = pedidas
            .Where(clave => !string.IsNullOrWhiteSpace(clave))
            .Select(clave => clave!.Trim())
            .ToHashSet(StringComparer.Ordinal);

        var desconocidas = claves
            .Where(clave => !Columnas.Any(columna => columna.Clave == clave))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (desconocidas.Length > 0)
        {
            var nombradas = string.Join(", ", desconocidas.Take(5).Select(Recortar));
            return new ErrorSeleccionColumnas("Exportacion.ColumnaDesconocida",
                $"Columna desconocida para este listado: {nombradas}.");
        }

        if (claves.Count == 0)
        {
            return new ErrorSeleccionColumnas("Exportacion.SinColumnas",
                "Elegí al menos una columna para exportar.");
        }

        seleccion = Columnas.Where(columna => claves.Contains(columna.Clave)).ToArray();
        return null;
    }

    private static string Recortar(string clave) =>
        clave.Length <= LargoMaximoClaveEnMensaje ? clave : clave[..LargoMaximoClaveEnMensaje] + "…";
}
