namespace Mantaras.Juridico.Application.Features.DiasInhabiles.Importacion;

// Fuentes con las que se importaron o se importan calendarios. Los registros y las
// sincronizaciones guardan el código de su fuente: el nombre se resuelve con este
// catálogo y nunca con el proveedor configurado hoy, para no reetiquetar el historial.
public static class FuentesFeriados
{
    // Proveedor anterior (hasta diciembre de 2026). Solo se conserva su procedencia.
    public const string ArgentinaGobAr = "argentina.gob.ar";

    public const string ArgentinaDatos = "argentinadatos.com";

    private static readonly IReadOnlyDictionary<string, string> Nombres =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ArgentinaGobAr] = "Feriados nacionales - Ministerio del Interior (argentina.gob.ar)",
            [ArgentinaDatos] = "ArgentinaDatos (argentinadatos.com), con datos de La Nación",
        };

    // Página pública de cada fuente (para mostrarla y citarla: ArgentinaDatos pide citar el
    // servicio). Los registros no guardan la URL exacta del recurso; la de cada importación
    // está en el calendario y en su historial.
    private static readonly IReadOnlyDictionary<string, string> Sitios =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ArgentinaGobAr] = "https://www.argentina.gob.ar/interior/feriados-nacionales",
            [ArgentinaDatos] = "https://argentinadatos.com",
        };

    public static string Nombre(string codigo) =>
        Nombres.TryGetValue(codigo, out var nombre) ? nombre : codigo;

    public static string? Sitio(string codigo) => Sitios.GetValueOrDefault(codigo);
}
