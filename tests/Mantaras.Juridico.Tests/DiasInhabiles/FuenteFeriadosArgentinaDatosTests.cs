using System.Net;
using System.Text;
using Mantaras.Juridico.Application.Features.DiasInhabiles;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Importacion;
using Mantaras.Juridico.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Mantaras.Juridico.Tests.DiasInhabiles;

public class FuenteFeriadosArgentinaDatosTests
{
    [Fact]
    public void Lee_la_respuesta_real_2026()
    {
        var (publicacion, error) = FuenteFeriadosArgentinaDatos.Leer(2026, "url", Fixtures.LeerArgentinaDatos(2026));

        Assert.Null(error);
        Assert.Equal(20, publicacion!.Registros.Count);
        Assert.Equal(FuentesFeriados.ArgentinaDatos, publicacion.Fuente);
        // ArgentinaDatos no informa fecha de publicación: no se inventa.
        Assert.Null(publicacion.FechaPublicacion);
        Assert.Equal(
            new[] { "inamovible", "puente", "trasladable" },
            publicacion.Registros.Select(x => x.Tipo).Distinct().Order()
        );
        Assert.Equal(new RegistroFuenteFeriado(new DateOnly(2026, 1, 1), "Año nuevo", "inamovible"), publicacion.Registros[0]);
    }

    [Theory]
    [InlineData(2025, 20)]
    [InlineData(2027, 16)]
    public void Lee_otras_respuestas_reales(int anio, int registros)
    {
        var (publicacion, error) = FuenteFeriadosArgentinaDatos.Leer(anio, "url", Fixtures.LeerArgentinaDatos(anio));

        Assert.Null(error);
        Assert.Equal(registros, publicacion!.Registros.Count);
    }

    [Theory]
    // Lista vacía o solo con fechas de otro año: no hay datos del año, nunca cobertura.
    [InlineData("[]")]
    [InlineData("[{\"fecha\":\"2027-01-01\",\"tipo\":\"inamovible\",\"nombre\":\"Año nuevo\"}]")]
    public void Sin_registros_del_anio_informa_anio_no_disponible(string json)
    {
        var (publicacion, error) = FuenteFeriadosArgentinaDatos.Leer(2026, "url", Encoding.UTF8.GetBytes(json));

        Assert.Null(publicacion);
        Assert.Equal(DiaInhabilErrors.AnioNoDisponible, error);
    }

    [Theory]
    [InlineData("no es json")]
    [InlineData("{\"error\":\"Not found\"}")]
    [InlineData("[{\"fecha\":\"2026-12-25\",\"nombre\":\"Navidad\"}]")]
    [InlineData("[{\"fecha\":\"25/12/2026\",\"tipo\":\"inamovible\",\"nombre\":\"Navidad\"}]")]
    [InlineData("[{\"fecha\":\"2026-12-25\",\"tipo\":\"inamovible\",\"nombre\":\"  \"}]")]
    [InlineData("[{\"fecha\":20261225,\"tipo\":\"inamovible\",\"nombre\":\"Navidad\"}]")]
    [InlineData("[\"2026-12-25\"]")]
    // Un registro ilegible descarta toda la publicación, no solo ese registro.
    [InlineData("[{\"fecha\":\"2026-12-25\",\"tipo\":\"inamovible\",\"nombre\":\"Navidad\"},{\"fecha\":\"2026-13-01\",\"tipo\":\"inamovible\",\"nombre\":\"X\"}]")]
    // Solo puentes: no es un calendario nacional completo.
    [InlineData("[{\"fecha\":\"2026-07-10\",\"tipo\":\"puente\",\"nombre\":\"Puente turístico no laborable\"}]")]
    public void Rechaza_datos_invalidos(string json)
    {
        var (publicacion, error) = FuenteFeriadosArgentinaDatos.Leer(2026, "url", Encoding.UTF8.GetBytes(json));

        Assert.Null(publicacion);
        Assert.Equal(DiaInhabilErrors.FuenteInvalida, error);
    }

    [Theory]
    // Respuesta real de ArgentinaDatos para un año sin datos.
    [InlineData(HttpStatusCode.NotFound, "application/json", "{\"error\":\"Not found\"}", "DiasInhabiles.AnioNoDisponible")]
    [InlineData(HttpStatusCode.OK, "application/json", "[]", "DiasInhabiles.AnioNoDisponible")]
    [InlineData(HttpStatusCode.InternalServerError, "application/json", "{}", "DiasInhabiles.FuenteNoDisponible")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "text/html", "<html></html>", "DiasInhabiles.FuenteNoDisponible")]
    [InlineData(HttpStatusCode.TooManyRequests, "application/json", "{}", "DiasInhabiles.FuenteNoDisponible")]
    [InlineData(HttpStatusCode.OK, "text/html", "<html></html>", "DiasInhabiles.FuenteInvalida")]
    [InlineData(HttpStatusCode.OK, "application/json", "{\"error\":\"x\"}", "DiasInhabiles.FuenteInvalida")]
    public async Task Traduce_respuestas_http(HttpStatusCode estado, string tipo, string cuerpo, string codigo)
    {
        var fuente = CrearFuente(_ => new HttpResponseMessage(estado)
        {
            Content = new StringContent(cuerpo, Encoding.UTF8, tipo),
        });

        var result = await fuente.ObtenerAsync(2026);

        Assert.True(result.IsFailure);
        Assert.Equal(codigo, result.Errors.Single().Code);
    }

    [Fact]
    public async Task Sin_conexion_informa_fuente_no_disponible()
    {
        var fuente = CrearFuente(_ => throw new HttpRequestException("sin red"));

        Assert.Equal(DiaInhabilErrors.FuenteNoDisponible, (await fuente.ObtenerAsync(2026)).Errors.Single());
    }

    [Fact]
    public async Task Timeout_informa_fuente_no_disponible()
    {
        var fuente = CrearFuente(_ => throw new TaskCanceledException("timeout"));

        Assert.Equal(DiaInhabilErrors.FuenteNoDisponible, (await fuente.ObtenerAsync(2026)).Errors.Single());
    }

    [Fact]
    public async Task Timeout_real_del_cliente_informa_fuente_no_disponible()
    {
        var opciones = new FeriadosNacionalesOptions { TimeoutSegundos = 1 };
        var cliente = new HttpClient(new HandlerLento());
        FuenteFeriadosArgentinaDatos.Configurar(cliente, opciones);
        var fuente = new FuenteFeriadosArgentinaDatos(
            cliente,
            Options.Create(opciones),
            NullLogger<FuenteFeriadosArgentinaDatos>.Instance
        );

        Assert.Equal(DiaInhabilErrors.FuenteNoDisponible, (await fuente.ObtenerAsync(2026)).Errors.Single());
    }

    [Theory]
    [InlineData(null, "https://api.argentinadatos.com/v1/feriados/2026")]
    [InlineData("https://espejo.local/feriados?anio={anio}", "https://espejo.local/feriados?anio=2026")]
    public async Task Usa_la_url_configurada(string? plantilla, string esperada)
    {
        Uri? pedida = null;
        var opciones = new FeriadosNacionalesOptions();

        if (plantilla is not null)
        {
            opciones.ArgentinaDatos.UrlPlantilla = plantilla;
        }

        var fuente = CrearFuente(
            request =>
            {
                pedida = request.RequestUri;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Fixtures.LeerArgentinaDatos(2026))
                    {
                        Headers = { { "Content-Type", "application/json; charset=utf-8" } },
                    },
                };
            },
            opciones
        );

        var result = await fuente.ObtenerAsync(2026);

        Assert.True(result.IsSuccess);
        Assert.Equal(esperada, pedida!.ToString());
        Assert.Equal(esperada, result.Value!.Url);
    }

    private static FuenteFeriadosArgentinaDatos CrearFuente(
        Func<HttpRequestMessage, HttpResponseMessage> responder,
        FeriadosNacionalesOptions? opciones = null
    ) => new(
        new HttpClient(new HandlerFalso(responder)),
        Options.Create(opciones ?? new FeriadosNacionalesOptions()),
        NullLogger<FuenteFeriadosArgentinaDatos>.Instance
    );

    private sealed class HandlerFalso : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public HandlerFalso(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(_responder(request));
    }

    private sealed class HandlerLento : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
