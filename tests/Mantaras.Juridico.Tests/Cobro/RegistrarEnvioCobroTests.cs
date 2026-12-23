using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Cobro;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Validators;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.Cobro;

// Registro de envíos en el administrativo SENTENCIA JUDICIAL: plazo propio, seguimiento
// independiente por envío y reintentos con la clave de solicitud.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class RegistrarEnvioCobroTests : IAsyncLifetime
{
    private readonly BaseAislada _base;
    private readonly Cobros _cobros;

    public RegistrarEnvioCobroTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
        _cobros = new Cobros(baseAislada, "REGISTRO");
    }

    private static DateOnly Hoy => Cobros.Hoy;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _cobros.LimpiarAsync();

    [FactConBase]
    public async Task El_plazo_se_calcula_en_dias_corridos_o_judiciales_desde_la_fecha_de_envio()
    {
        var escenario = await _cobros.CrearAsync("plazos");
        var inhabiles = await InhabilesAsync();
        var fecha = Hoy.AddDays(-200);

        foreach (var (cantidad, tipo) in new[]
        {
            (30, TipoDiasPlazoCobro.Corridos), (30, TipoDiasPlazoCobro.Judiciales),
            (120, TipoDiasPlazoCobro.Corridos), (120, TipoDiasPlazoCobro.Judiciales),
            (1, TipoDiasPlazoCobro.Corridos), (45, TipoDiasPlazoCobro.Judiciales),
        })
        {
            var result = await _cobros.RegistrarAsync(escenario.SentenciaId, escenario.ExpedienteId, fecha, cantidad, tipo);
            Assert.True(result.IsSuccess);
            var (envio, creado) = result.Value;

            var esperado = tipo == TipoDiasPlazoCobro.Corridos
                ? fecha.AddDays(cantidad)
                : SumarHabiles(fecha, cantidad, inhabiles);
            Assert.True(creado);
            Assert.Equal(esperado, envio.FechaVencimiento);
            Assert.Equal(esperado, envio.FechaSeguimiento);
            Assert.Equal((cantidad, tipo), (envio.Plazo!.Cantidad, envio.Plazo.TipoDias));
            Assert.Equal(
                cantidad == 1
                    ? "1 día corrido"
                    : $"{cantidad} días {(tipo == TipoDiasPlazoCobro.Corridos ? "corridos" : "judiciales")}",
                envio.Plazo.Descripcion
            );
            Assert.Equal((escenario.SentenciaId, escenario.ExpedienteId), (envio.CasoId, envio.ExpedienteId));
            Assert.Equal(EstadoEnvioCobro.Vigente, envio.Estado);
            Assert.Equal(EstadoEntradaAgenda.Pendiente, envio.EstadoSeguimiento);
            Assert.Equal("editor", envio.UsuarioRegistro);

            await using var db = _base.CrearContexto();
            var entrada = await db.EntradasAgenda.AsNoTracking()
                .Include(x => x.Casos).Include(x => x.Expedientes)
                .SingleAsync(x => x.EntradaAgendaId == envio.EntradaAgendaId);
            Assert.Equal(esperado, entrada.FechaVencimiento);
            Assert.Contains(envio.Plazo.Descripcion, entrada.Descripcion);
            Assert.Contains("de la cédula", entrada.Descripcion);
            Assert.Equal(new[] { escenario.SentenciaId }, entrada.Casos.Select(x => x.CasoId));
            Assert.Equal(new[] { escenario.ExpedienteId }, entrada.Expedientes.Select(x => x.ExpedienteId));
        }

        // La regla persistida no cambia: el plazo es de cada envío.
        await using (var db = _base.CrearContexto())
        {
            var regla = await db.ReglasVencimiento.AsNoTracking()
                .SingleAsync(x => x.Codigo == ReglaVencimiento.CodigoSeguimientoCobroJudicial);
            Assert.Equal((120, TipoComputoPlazo.DiasHabiles), (regla.CantidadDias, regla.TipoComputo));
        }

        var envios = await EnviosAsync(escenario.SentenciaId);
        Assert.Equal(6, envios.Length);
        Assert.Equal(6, envios.Select(x => x.AgendaGeneracionReglaId).Distinct().Count());
    }

    [FactConBase]
    public async Task Cada_envio_tiene_su_seguimiento_y_completar_uno_no_cambia_los_otros()
    {
        var escenario = await _cobros.CrearAsync("independientes");
        var cedula = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-10), plazo: 30);
        var oficio = (await _cobros.RegistrarAsync(
            escenario.SentenciaId, escenario.ExpedienteId, Hoy.AddDays(-10), 30, TipoDiasPlazoCobro.Corridos,
            documento: TipoDocumentoCobro.Oficio
        )).Value.Envio;

        await using (var db = _base.CrearContexto())
        {
            var completada = await Cobros.Agenda(db).CambiarEstadoAsync(
                cedula.EntradaAgendaId,
                new Application.Features.Agenda.Requests.CambiarEstadoAgendaRequest { Estado = EstadoEntradaAgenda.Completada }
            );
            Assert.True(completada.IsSuccess);
        }

        var lista = await ListarAsync(escenario.SentenciaId);
        Assert.Equal(EstadoEntradaAgenda.Completada, lista.Single(x => x.EnvioCobroExpedienteId == cedula.EnvioCobroExpedienteId).EstadoSeguimiento);
        var otro = lista.Single(x => x.EnvioCobroExpedienteId == oficio.EnvioCobroExpedienteId);
        Assert.Equal(EstadoEntradaAgenda.Pendiente, otro.EstadoSeguimiento);
        Assert.Equal(Hoy.AddDays(20), otro.FechaVencimiento);
        Assert.Contains("del oficio", await DescripcionAsync(oficio.EntradaAgendaId));
    }

    [FactConBase]
    public async Task La_misma_clave_con_los_mismos_datos_devuelve_el_envio_sin_crear_otro()
    {
        var escenario = await _cobros.CrearAsync("reintento");
        var fecha = Hoy.AddDays(-3);
        var primero = await _cobros.RegistrarAsync(escenario.SentenciaId, escenario.ExpedienteId, fecha, 30, clave: "clave-1");
        var segundo = await _cobros.RegistrarAsync(
            escenario.SentenciaId, escenario.ExpedienteId, fecha, 30, clave: "  clave-1 ", usuario: "otro"
        );

        Assert.True(primero.Value.Creado);
        Assert.False(segundo.Value.Creado);
        Assert.Equal(primero.Value.Envio.EnvioCobroExpedienteId, segundo.Value.Envio.EnvioCobroExpedienteId);
        Assert.Equal("editor", segundo.Value.Envio.UsuarioRegistro);
        Assert.Single(await EnviosAsync(escenario.SentenciaId));

        // Aunque después se anule, el reintento devuelve ese envío (anulado) y no registra otro.
        await using (var db = _base.CrearContexto())
        {
            await Cobros.Servicio(db, "ana").AnularEnvioAsync(primero.Value.Envio.EnvioCobroExpedienteId, new AnularEnvioCobroRequest());
        }

        var tercero = await _cobros.RegistrarAsync(escenario.SentenciaId, escenario.ExpedienteId, fecha, 30, clave: "clave-1");
        Assert.False(tercero.Value.Creado);
        Assert.Equal(EstadoEnvioCobro.Anulado, tercero.Value.Envio.Estado);
        Assert.Single(await EnviosAsync(escenario.SentenciaId));
    }

    [FactConBase]
    public async Task La_misma_clave_con_otros_datos_es_un_conflicto()
    {
        var escenario = await _cobros.CrearAsync("conflicto");
        var fecha = Hoy.AddDays(-3);
        Assert.True((await _cobros.RegistrarAsync(escenario.SentenciaId, escenario.ExpedienteId, fecha, 30, clave: "k")).IsSuccess);

        foreach (var (otraFecha, plazo, tipo, documento) in new[]
        {
            (fecha.AddDays(-1), 30, TipoDiasPlazoCobro.Judiciales, TipoDocumentoCobro.Cedula),
            (fecha, 31, TipoDiasPlazoCobro.Judiciales, TipoDocumentoCobro.Cedula),
            (fecha, 30, TipoDiasPlazoCobro.Corridos, TipoDocumentoCobro.Cedula),
            (fecha, 30, TipoDiasPlazoCobro.Judiciales, TipoDocumentoCobro.Oficio),
        })
        {
            var result = await _cobros.RegistrarAsync(
                escenario.SentenciaId, escenario.ExpedienteId, otraFecha, plazo, tipo, "k", documento
            );
            Assert.Equal(CobroErrors.ClaveSolicitudReutilizada, Assert.Single(result.Errors));
        }

        Assert.Single(await EnviosAsync(escenario.SentenciaId));

        // La clave es por administrativo: en otro administrativo se puede repetir.
        var otro = await _cobros.CrearAsync("conflicto otro");
        Assert.True((await _cobros.RegistrarAsync(otro.SentenciaId, otro.ExpedienteId, fecha, 30, clave: "k")).Value.Creado);
    }

    [FactConBase]
    public async Task Registros_simultaneos_con_la_misma_clave_crean_uno_solo()
    {
        for (var vuelta = 0; vuelta < 5; vuelta++)
        {
            var escenario = await _cobros.CrearAsync($"simultaneo {vuelta}");
            var largada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tareas = Enumerable.Range(0, 6).Select(async _ =>
            {
                await largada.Task;
                return await _cobros.RegistrarAsync(escenario.SentenciaId, escenario.ExpedienteId, Hoy, 30, clave: "doble-clic");
            }).ToArray();
            largada.SetResult();

            var resultados = await Task.WhenAll(tareas).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.All(resultados, x => Assert.True(x.IsSuccess));
            Assert.Equal(1, resultados.Count(x => x.Value.Creado));
            Assert.Single(resultados.Select(x => x.Value.Envio.EnvioCobroExpedienteId).Distinct());
            Assert.Single(await EnviosAsync(escenario.SentenciaId));
        }
    }

    [FactConBase]
    public async Task Rechaza_administrativos_y_judiciales_que_no_corresponden()
    {
        var escenario = await _cobros.CrearAsync("rechazos");
        var otroJudicial = await _cobros.CrearAsync("rechazos otro");

        async Task Rechaza(long casoId, long expedienteId, Application.Common.Results.Error error)
        {
            var result = await _cobros.RegistrarAsync(casoId, expedienteId, Hoy);
            Assert.Equal(error, Assert.Single(result.Errors));
        }

        await Rechaza(-1, escenario.ExpedienteId, CobroErrors.AdministrativoNoEncontrado);
        // El administrativo original del judicial no es de cobro.
        await Rechaza(escenario.OriginalId, escenario.ExpedienteId, CobroErrors.AdministrativoNoEsDeCobro);
        await Rechaza(escenario.SentenciaId, otroJudicial.ExpedienteId, CobroErrors.JudicialNoVinculado);

        await using (var db = _base.CrearContexto())
        {
            await db.Expedientes.Where(x => x.ExpedienteId == escenario.ExpedienteId)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Activo, false));
        }

        await Rechaza(escenario.SentenciaId, escenario.ExpedienteId, CobroErrors.JudicialInactivo);

        await using (var db = _base.CrearContexto())
        {
            await db.Casos.Where(x => x.CasoId == escenario.SentenciaId)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Activo, false));
        }

        await Rechaza(escenario.SentenciaId, escenario.ExpedienteId, CobroErrors.AdministrativoInactivo);
        Assert.Empty(await EnviosAsync(escenario.SentenciaId));

        await using (var db = _base.CrearContexto())
        {
            Assert.Equal(0, await db.AgendaGeneracionesReglas.CountAsync(x => x.ExpedienteOrigenId == escenario.ExpedienteId));
        }
    }

    [Fact]
    public async Task Validaciones_del_pedido()
    {
        var validador = new RegistrarEnvioCobroAdministrativoRequestValidator();
        RegistrarEnvioCobroAdministrativoRequest Pedido() => new()
        {
            ExpedienteId = 1, TipoDocumento = TipoDocumentoCobro.Cedula, FechaEnvio = Hoy,
            PlazoCantidad = 120, TipoDias = TipoDiasPlazoCobro.Judiciales, ClaveSolicitud = "k",
        };

        Assert.True((await validador.ValidateAsync(Pedido())).IsValid);

        var casos = new Action<RegistrarEnvioCobroAdministrativoRequest>[]
        {
            x => x.ExpedienteId = 0,
            x => x.FechaEnvio = Hoy.AddDays(1),
            x => x.FechaEnvio = default,
            x => x.PlazoCantidad = 0,
            x => x.PlazoCantidad = 3651,
            x => x.TipoDias = (TipoDiasPlazoCobro)9,
            x => x.TipoDocumento = (TipoDocumentoCobro)9,
            x => x.ClaveSolicitud = " ",
            x => x.ClaveSolicitud = new string('k', 101),
        };

        foreach (var cambio in casos)
        {
            var pedido = Pedido();
            cambio(pedido);
            Assert.False((await validador.ValidateAsync(pedido)).IsValid);
        }

        var limite = Pedido();
        limite.PlazoCantidad = 3650;
        limite.ClaveSolicitud = new string('k', 100);
        Assert.True((await validador.ValidateAsync(limite)).IsValid);

        Assert.True((await new AnularEnvioCobroRequestValidator().ValidateAsync(new AnularEnvioCobroRequest { Motivo = new string('m', 500) })).IsValid);
        Assert.False((await new AnularEnvioCobroRequestValidator().ValidateAsync(new AnularEnvioCobroRequest { Motivo = new string('m', 501) })).IsValid);
    }

    [FactConBase]
    public async Task La_base_rechaza_plazos_incompletos_o_fuera_de_rango()
    {
        var escenario = await _cobros.CrearAsync("restricciones");
        var envio = await _cobros.RegistrarOkAsync(escenario, Hoy);

        foreach (var sql in new[]
        {
            """UPDATE "EnviosCobroExpedientes" SET "PlazoTipoDias" = NULL WHERE "EnvioCobroExpedienteId" = {0}""",
            """UPDATE "EnviosCobroExpedientes" SET "PlazoCantidad" = 0 WHERE "EnvioCobroExpedienteId" = {0}""",
            """UPDATE "EnviosCobroExpedientes" SET "PlazoCantidad" = 3651 WHERE "EnvioCobroExpedienteId" = {0}""",
            """UPDATE "EnviosCobroExpedientes" SET "PlazoTipoDias" = 3 WHERE "EnvioCobroExpedienteId" = {0}""",
            """UPDATE "EnviosCobroExpedientes" SET "FechaAnulacion" = now() WHERE "EnvioCobroExpedienteId" = {0}""",
            """UPDATE "EnviosCobroExpedientes" SET "MotivoAnulacion" = 'x' WHERE "EnvioCobroExpedienteId" = {0}""",
            """UPDATE "EnviosCobroExpedientes" SET "FechaAnulacion" = now(), "UsuarioAnulacion" = 'a', "FechaRetiro" = now(), "UsuarioRetiro" = 'b' WHERE "EnvioCobroExpedienteId" = {0}""",
        })
        {
            await using var db = _base.CrearContexto();
            await Assert.ThrowsAsync<Npgsql.PostgresException>(
                () => db.Database.ExecuteSqlRawAsync(sql, envio.EnvioCobroExpedienteId)
            );
        }
    }

    private static DateOnly SumarHabiles(DateOnly fecha, int cantidad, IReadOnlySet<DateOnly> inhabiles)
    {
        while (cantidad > 0)
        {
            fecha = fecha.AddDays(1);
            if (fecha.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !inhabiles.Contains(fecha))
            {
                cantidad--;
            }
        }

        return fecha;
    }

    private async Task<IReadOnlySet<DateOnly>> InhabilesAsync()
    {
        await using var db = _base.CrearContexto();
        return (await db.DiasInhabiles.Where(x => x.Activo).Select(x => x.Fecha).ToListAsync()).ToHashSet();
    }

    private async Task<EnvioCobroExpediente[]> EnviosAsync(long casoId)
    {
        await using var db = _base.CrearContexto();
        return await db.EnviosCobroExpedientes.AsNoTracking().Where(x => x.CasoId == casoId).ToArrayAsync();
    }

    private async Task<IReadOnlyCollection<Application.Features.Expedientes.Responses.EnvioCobroResponse>> ListarAsync(long casoId)
    {
        await using var db = _base.CrearContexto();
        return (await Cobros.Servicio(db, "consulta").ListarEnviosDeAdministrativoAsync(casoId)).Value!;
    }

    private async Task<string?> DescripcionAsync(long entradaId)
    {
        await using var db = _base.CrearContexto();
        return await db.EntradasAgenda.Where(x => x.EntradaAgendaId == entradaId).Select(x => x.Descripcion).SingleAsync();
    }
}
