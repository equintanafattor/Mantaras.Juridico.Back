using System.Globalization;
using System.Net;
using System.Text.Json;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.DiasInhabiles;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Importacion;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mantaras.Juridico.Infrastructure.Services;

// GET /v1/feriados/{año} de ArgentinaDatos: [{ "fecha": "yyyy-MM-dd", "tipo": "...", "nombre": "..." }].
// Comportamiento verificado el 03/12/2026 (la documentación no detalla errores ni tipos):
// - Año sin datos: 404 con { "error": "Not found" } (2016–2020, 2028 en adelante).
// - Tipos: inamovible, trasladable y puente. No publica no laborables ni feriados regionales.
// - No informa fecha de publicación ni de actualización.
// La lectura es estricta: ante cualquier registro ilegible se descarta toda la publicación.
public sealed class FuenteFeriadosArgentinaDatos : IFuenteFeriadosNacionales
{
    private const long TamanioMaximoBytes = 2 * 1024 * 1024;

    private readonly HttpClient _httpClient;
    private readonly FeriadosNacionalesOptions _options;
    private readonly ILogger<FuenteFeriadosArgentinaDatos> _logger;

    public FuenteFeriadosArgentinaDatos(
        HttpClient httpClient,
        IOptions<FeriadosNacionalesOptions> options,
        ILogger<FuenteFeriadosArgentinaDatos> logger
    )
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    internal static void Configurar(HttpClient httpClient, FeriadosNacionalesOptions options)
    {
        httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSegundos));
        httpClient.MaxResponseContentBufferSize = TamanioMaximoBytes;
    }

    public string Codigo => FuentesFeriados.ArgentinaDatos;

    public string Nombre => FuentesFeriados.Nombre(Codigo);

    public string ConstruirUrl(int anio) =>
        _options.ArgentinaDatos.UrlPlantilla.Replace(
            "{anio}",
            anio.ToString(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );

    public async Task<Result<PublicacionFeriadosNacionales>> ObtenerAsync(
        int anio,
        CancellationToken cancellationToken = default
    )
    {
        var url = ConstruirUrl(anio);
        byte[] contenido;

        try
        {
            using var respuesta = await _httpClient.GetAsync(url, cancellationToken);

            if (respuesta.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return Result<PublicacionFeriadosNacionales>.Failure(
                    DiaInhabilErrors.AnioNoDisponible
                );
            }

            if (!respuesta.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "ArgentinaDatos respondió {Estado} para {Url}.",
                    (int)respuesta.StatusCode,
                    url
                );
                return Result<PublicacionFeriadosNacionales>.Failure(
                    DiaInhabilErrors.FuenteNoDisponible
                );
            }

            var tipoContenido = respuesta.Content.Headers.ContentType?.MediaType;

            if (tipoContenido is null || !tipoContenido.Contains("json", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "ArgentinaDatos devolvió {TipoContenido} en lugar de JSON para {Url}.",
                    tipoContenido,
                    url
                );
                return Result<PublicacionFeriadosNacionales>.Failure(
                    DiaInhabilErrors.FuenteInvalida
                );
            }

            contenido = await respuesta.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("ArgentinaDatos no respondió a tiempo: {Url}.", url);
            return Result<PublicacionFeriadosNacionales>.Failure(
                DiaInhabilErrors.FuenteNoDisponible
            );
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "No se pudo consultar ArgentinaDatos: {Url}.", url);
            return Result<PublicacionFeriadosNacionales>.Failure(
                DiaInhabilErrors.FuenteNoDisponible
            );
        }

        var lectura = Leer(anio, url, contenido);

        if (lectura.Error is { } error)
        {
            _logger.LogWarning(
                "ArgentinaDatos devolvió una publicación no utilizable para {Url}: {Codigo}.",
                url,
                error.Code
            );
            return Result<PublicacionFeriadosNacionales>.Failure(error);
        }

        return Result<PublicacionFeriadosNacionales>.Success(lectura.Publicacion!);
    }

    internal static (PublicacionFeriadosNacionales? Publicacion, Error? Error) Leer(
        int anio,
        string url,
        byte[] contenido
    )
    {
        try
        {
            using var documento = JsonDocument.Parse(contenido);
            var raiz = documento.RootElement;

            if (raiz.ValueKind != JsonValueKind.Array)
            {
                return (null, DiaInhabilErrors.FuenteInvalida);
            }

            var registros = new List<RegistroFuenteFeriado>();

            foreach (var elemento in raiz.EnumerateArray())
            {
                var registro = LeerRegistro(elemento);

                if (registro is null)
                {
                    return (null, DiaInhabilErrors.FuenteInvalida);
                }

                registros.Add(registro);
            }

            // Una lista vacía no prueba que el año no tenga feriados: significa que la
            // fuente no tiene datos de ese año. Nunca se toma como cobertura.
            if (!registros.Any(x => x.Fecha.Year == anio))
            {
                return (null, DiaInhabilErrors.AnioNoDisponible);
            }

            // Registros del año sin ningún feriado nacional: no es un calendario completo.
            if (!registros.Any(x =>
                x.Fecha.Year == anio && PlanificadorImportacionFeriados.EsFeriadoNacional(x.Tipo)
            ))
            {
                return (null, DiaInhabilErrors.FuenteInvalida);
            }

            return (
                new PublicacionFeriadosNacionales(
                    anio,
                    url,
                    FechaPublicacion: null,
                    registros,
                    FuentesFeriados.ArgentinaDatos
                ),
                null
            );
        }
        catch (Exception exception) when (
            exception is JsonException or InvalidOperationException or FormatException
        )
        {
            return (null, DiaInhabilErrors.FuenteInvalida);
        }
    }

    private static RegistroFuenteFeriado? LeerRegistro(JsonElement elemento)
    {
        if (elemento.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var fechaTexto = LeerTexto(elemento, "fecha");
        var nombre = LeerTexto(elemento, "nombre");
        var tipo = LeerTexto(elemento, "tipo");

        if (
            fechaTexto is null
            || string.IsNullOrWhiteSpace(nombre)
            || string.IsNullOrWhiteSpace(tipo)
            || !DateOnly.TryParseExact(
                fechaTexto,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var fecha
            )
        )
        {
            return null;
        }

        return new RegistroFuenteFeriado(fecha, nombre.Trim(), tipo.Trim());
    }

    private static string? LeerTexto(JsonElement elemento, string propiedad) =>
        elemento.TryGetProperty(propiedad, out var valor) && valor.ValueKind == JsonValueKind.String
            ? valor.GetString()
            : null;
}
