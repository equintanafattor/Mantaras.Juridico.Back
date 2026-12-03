using Mantaras.Juridico.Application.Features.DiasInhabiles.Importacion;
using Mantaras.Juridico.Infrastructure.Services;

namespace Mantaras.Juridico.Tests.DiasInhabiles;

internal static class Fixtures
{
    public static byte[] Leer(int anio) => File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", $"holidays-{anio}-es.json")
    );

    public static PublicacionFeriadosNacionales Publicacion(int anio) =>
        FuenteFeriadosArgentinaGobAr.Leer(anio, $"https://fixture/{anio}", Leer(anio))
        ?? throw new InvalidOperationException($"Fixture {anio} inválido.");

    // Respuestas reales de https://api.argentinadatos.com/v1/feriados/{anio} del 2026-12-03.
    public static byte[] LeerArgentinaDatos(int anio) => File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", $"argentinadatos-{anio}.json")
    );

    public static PublicacionFeriadosNacionales PublicacionArgentinaDatos(int anio) =>
        FuenteFeriadosArgentinaDatos.Leer(anio, $"https://fixture-ad/{anio}", LeerArgentinaDatos(anio)).Publicacion
        ?? throw new InvalidOperationException($"Fixture ArgentinaDatos {anio} inválido.");
}
