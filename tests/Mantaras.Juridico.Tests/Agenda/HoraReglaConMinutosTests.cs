using System.Text.Json;
using System.Text.Json.Serialization;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Serialization;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Agenda.Validators;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.Agenda;

// La hora sugerida de una regla admite minutos en todo el recorrido: JSON, validación,
// base, aplicación y recordatorios. Editar la hora no recalcula lo ya generado.
public class HoraReglaConMinutosContratoTests
{
    // Mismas opciones que la API: defaults web + enums como string.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(), new HoraJsonConverter() },
    };

    [Theory]
    [InlineData("\"08:30\"", 8, 30)]
    [InlineData("\"14:45\"", 14, 45)]
    [InlineData("\"08:30:00\"", 8, 30)]
    [InlineData("\"23:59\"", 23, 59)]
    public void El_request_acepta_horas_con_minutos(string hora, int horas, int minutos)
    {
        var request = JsonSerializer.Deserialize<GuardarReglaVencimientoRequest>(
            $$"""{ "tipoEntradaAgendaId": 1, "nombre": "Regla", "cantidadDias": 5, "tipoComputo": "DiasHabiles", "horaSugerida": {{hora}} }""",
            Json
        )!;

        Assert.Equal(new TimeOnly(horas, minutos), request.HoraSugerida);
        Assert.True(new GuardarReglaVencimientoRequestValidator().Validate(request).IsValid);
    }

    [Theory]
    [InlineData("\"0830\"")]
    [InlineData("\"8.30\"")]
    [InlineData("\"24:00\"")]
    [InlineData("\"08:60\"")]
    [InlineData("830")]
    public void Rechaza_horas_mal_formadas(string hora)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<GuardarReglaVencimientoRequest>(
            $$"""{ "horaSugerida": {{hora}} }""",
            Json
        ));
    }

    // Sin el conversor de la API, .NET 8 rechaza "08:30": esa era la falla.
    [Fact]
    public void Sin_el_conversor_net8_exige_segundos()
    {
        var sinConversor = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<GuardarReglaVencimientoRequest>(
            """{ "horaSugerida": "08:30" }""",
            sinConversor
        ));
    }

    [Fact]
    public void La_respuesta_devuelve_la_hora_con_minutos()
    {
        var json = JsonSerializer.Serialize(new ReglaVencimientoResponse { HoraSugerida = new TimeOnly(14, 45) }, Json);

        Assert.Contains("\"horaSugerida\":\"14:45:00\"", json);
    }
}

[Collection(ColeccionBaseAislada.Nombre)]
public sealed class HoraReglaConMinutosTests : IAsyncLifetime
{
    private readonly BaseAislada _base;
    private readonly string _marca = "HORA " + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    public HoraReglaConMinutosTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await using var db = _base.CrearContexto();
        var reglas = await db.ReglasVencimiento.Where(x => x.Nombre.StartsWith(_marca)).Select(x => x.ReglaVencimientoId).ToArrayAsync();
        var entradas = await db.AgendaGeneracionesReglas
            .Where(x => reglas.Contains(x.ReglaVencimientoId)).Select(x => x.EntradaAgendaId).ToArrayAsync();
        await db.AgendaGeneracionesReglas.Where(x => reglas.Contains(x.ReglaVencimientoId)).ExecuteDeleteAsync();
        await db.RecordatoriosAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.RecordatoriosPredeterminadosReglasVencimiento.Where(x => reglas.Contains(x.ReglaVencimientoId)).ExecuteDeleteAsync();
        await db.ReglasVencimiento.Where(x => reglas.Contains(x.ReglaVencimientoId)).ExecuteDeleteAsync();
        await db.TiposEntradaAgenda.Where(x => x.Nombre.StartsWith(_marca)).ExecuteDeleteAsync();
    }

    [FactConBase]
    public async Task Guarda_aplica_y_avisa_con_minutos_sin_recalcular_lo_generado()
    {
        var tipoId = await CrearTipoAsync();

        // Alta con 08:30: se guarda y se devuelve igual.
        var creada = (await Reglas().CrearAsync(Regla(tipoId, new TimeOnly(8, 30)))).Value!;
        Assert.Equal(new TimeOnly(8, 30), creada.HoraSugerida);
        Assert.Equal(new TimeOnly(8, 30), (await Reglas().ObtenerPorIdAsync(creada.ReglaVencimientoId)).Value!.HoraSugerida);

        // Aviso predeterminado de la regla: 90 minutos antes del vencimiento.
        await using (var db = _base.CrearContexto())
        {
            db.RecordatoriosPredeterminadosReglasVencimiento.Add(new RecordatorioPredeterminadoReglaVencimiento
            {
                ReglaVencimientoId = creada.ReglaVencimientoId, MinutosAnticipacion = 90,
                FechaCreacion = DateTime.UtcNow, Activo = true,
            });
            await db.SaveChangesAsync();
        }

        var aplicada = await AplicarAsync(creada.ReglaVencimientoId);
        Assert.Equal(new DateOnly(2027, 3, 11), aplicada.FechaCalculada);
        Assert.Equal(new TimeOnly(8, 30), aplicada.Entrada.HoraVencimiento);
        Assert.Equal(new TimeOnly(8, 30), aplicada.Entrada.HoraInicio);

        // 11/03/2027 08:30 en Buenos Aires (UTC-3) - 90 min = 10:00 UTC.
        var avisos = await AvisosAsync(aplicada.Entrada.EntradaAgendaId);
        Assert.Equal(new DateTime(2027, 3, 11, 10, 0, 0, DateTimeKind.Utc), Assert.Single(avisos));

        // Cambiar la hora de la regla a 14:45 no toca la entrada ya generada.
        var editada = (await Reglas().ActualizarAsync(creada.ReglaVencimientoId, Regla(tipoId, new TimeOnly(14, 45)))).Value!;
        Assert.Equal(new TimeOnly(14, 45), editada.HoraSugerida);

        await using (var db = _base.CrearContexto())
        {
            var entrada = await db.EntradasAgenda.AsNoTracking().SingleAsync(x => x.EntradaAgendaId == aplicada.Entrada.EntradaAgendaId);
            Assert.Equal((new TimeOnly(8, 30), new TimeOnly(8, 30)), (entrada.HoraInicio, entrada.HoraVencimiento));
        }

        Assert.Equal(avisos, await AvisosAsync(aplicada.Entrada.EntradaAgendaId));

        // Una aplicación nueva usa la hora nueva.
        var nueva = await AplicarAsync(creada.ReglaVencimientoId);
        Assert.Equal(new TimeOnly(14, 45), nueva.Entrada.HoraVencimiento);
        Assert.Equal(
            new DateTime(2027, 3, 11, 16, 15, 0, DateTimeKind.Utc),
            Assert.Single(await AvisosAsync(nueva.Entrada.EntradaAgendaId))
        );
    }

    private GuardarReglaVencimientoRequest Regla(long tipoId, TimeOnly hora) => new()
    {
        TipoEntradaAgendaId = tipoId,
        Nombre = $"{_marca} regla",
        CantidadDias = 10,
        TipoComputo = TipoComputoPlazo.DiasCorridos,
        HoraSugerida = hora,
    };

    private async Task<AplicacionReglaVencimientoResponse> AplicarAsync(long reglaId)
    {
        var result = await Reglas().AplicarAsync(reglaId, new AplicarReglaVencimientoRequest
        {
            FechaBase = new DateOnly(2027, 3, 1),
            OrigenFechaBase = OrigenFechaBaseAgenda.Manual,
            ClaveIdempotencia = Guid.NewGuid().ToString("N"),
        });
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return result.Value!;
    }

    private async Task<long> CrearTipoAsync()
    {
        await using var db = _base.CrearContexto();
        var tipo = new TipoEntradaAgenda { Nombre = $"{_marca} tipo", FechaCreacion = DateTime.UtcNow, Activo = true };
        db.TiposEntradaAgenda.Add(tipo);
        await db.SaveChangesAsync();
        return tipo.TipoEntradaAgendaId;
    }

    private async Task<DateTime[]> AvisosAsync(long entradaId)
    {
        await using var db = _base.CrearContexto();
        return await db.RecordatoriosAgenda
            .Where(x => x.EntradaAgendaId == entradaId && x.Activo)
            .OrderBy(x => x.FechaProgramadaUtc).Select(x => x.FechaProgramadaUtc).ToArrayAsync();
    }

    private ReglasVencimientoService Reglas() =>
        new(new AgendaRepository(_base.CrearContexto()), new UsuarioFalso());

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "hora";
    }
}
