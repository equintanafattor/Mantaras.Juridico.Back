using Mantaras.Juridico.Application.Features.Casos.Requests;
using Mantaras.Juridico.Application.Features.Cobro;
using Mantaras.Juridico.Application.Features.Cobro.Responses;
using Mantaras.Juridico.Application.Features.Cobro.Services;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.Cobro;

// Alta del administrativo SENTENCIA JUDICIAL desde el judicial: borrador con los datos del
// administrativo original, alta con vínculo automático y una sola por judicial.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class AltaAdministrativoCobroTests : IAsyncLifetime
{
    private readonly BaseAislada _base;
    private readonly Cobros _cobros;

    public AltaAdministrativoCobroTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
        _cobros = new Cobros(baseAislada, "ALTA");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _cobros.LimpiarAsync();

    [FactConBase]
    public async Task Borrador_precarga_titulo_tipo_y_clientes_del_original()
    {
        var escenario = await _cobros.CrearAsync("borrador", conSentencia: false, clientes: 2);
        await using (var db = _base.CrearContexto())
        {
            await db.Casos.Where(x => x.CasoId == escenario.OriginalId).ExecuteUpdateAsync(x => x
                .SetProperty(c => c.NumeroExpedienteAnses, " 123 ")
                .SetProperty(c => c.NumeroBeneficio, "B-9"));
        }

        var borrador = await BorradorAsync(escenario.ExpedienteId);

        Assert.Null(borrador.AdministrativoCobroExistenteId);
        Assert.Equal(await _cobros.TipoSentenciaIdAsync(), borrador.TipoExpedienteAdministrativoId);
        Assert.Equal($"{_cobros.Marca} borrador judicial", borrador.Titulo);
        Assert.Equal(string.Empty, borrador.FaseInterna);
        Assert.Equal(("123", "B-9"), (borrador.NumeroExpedienteAnses, borrador.NumeroBeneficio));
        Assert.Equal(2, borrador.Clientes.Count);
        var principal = borrador.Clientes.First();
        Assert.True(principal.EsPrincipal);
        Assert.Equal(TipoParticipacionCliente.Titular, principal.TipoParticipacion);
        Assert.False(borrador.Clientes.Last().EsPrincipal);
    }

    [FactConBase]
    public async Task Borrador_sin_clientes_o_con_datos_distintos_no_inventa_valores()
    {
        var sinClientes = await _cobros.CrearAsync("sin clientes", conSentencia: false, clientes: 0);
        var borrador = await BorradorAsync(sinClientes.ExpedienteId);
        Assert.Empty(borrador.Clientes);

        // Dos administrativos con ANSES distintos y un principal en cada uno: nada se elige.
        var dos = await _cobros.CrearAsync("dos originales", conSentencia: false);
        var otro = await _cobros.CrearAsync("dos originales b", conSentencia: false);
        await using (var db = _base.CrearContexto())
        {
            db.CasosExpedientes.Add(new CasoExpediente { CasoId = otro.OriginalId, ExpedienteId = dos.ExpedienteId });
            await db.SaveChangesAsync();
            await db.Casos.Where(x => x.CasoId == dos.OriginalId).ExecuteUpdateAsync(x => x.SetProperty(c => c.NumeroExpedienteAnses, "1"));
            await db.Casos.Where(x => x.CasoId == otro.OriginalId).ExecuteUpdateAsync(x => x.SetProperty(c => c.NumeroExpedienteAnses, "2"));
        }

        borrador = await BorradorAsync(dos.ExpedienteId);
        Assert.Null(borrador.NumeroExpedienteAnses);
        Assert.Equal(2, borrador.Clientes.Count);
        Assert.All(borrador.Clientes, x => Assert.False(x.EsPrincipal));

        await using (var db = _base.CrearContexto())
        {
            Assert.Equal(
                CobroErrors.JudicialNoEncontrado,
                Assert.Single((await Cobros.Servicio(db, "x").ObtenerBorradorAsync(-1)).Errors)
            );
        }
    }

    [FactConBase]
    public async Task Alta_crea_el_sentencia_vinculado_y_aparece_en_cobro()
    {
        var escenario = await _cobros.CrearAsync("alta", conSentencia: false);
        var borrador = await BorradorAsync(escenario.ExpedienteId);

        var result = await CrearAsync(escenario.ExpedienteId, Pedido(borrador, titulo: $"{_cobros.Marca} alta editada"));

        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        var creado = result.Value!;
        Assert.Equal($"{_cobros.Marca} alta editada", creado.Caso.Titulo);
        Assert.Equal(borrador.TipoExpedienteAdministrativoId, creado.Caso.TipoExpedienteAdministrativoId);
        Assert.True(creado.Caso.EsSentenciaJudicial);

        await using (var db = _base.CrearContexto())
        {
            var servicioCasos = new Application.Features.Casos.Services.CasosService(
                new Infrastructure.Persistence.Repositories.CasoRepository(db), new Infrastructure.Persistence.Repositories.ClienteRepository(db),
                new UsuarioDePrueba("consulta"), new Infrastructure.Persistence.Repositories.TipoBeneficioRepository(db),
                new Infrastructure.Persistence.Repositories.TipoExpedienteAdministrativoRepository(db),
                new Infrastructure.Persistence.Repositories.JuzgadoRepository(db));
            Assert.True((await servicioCasos.ObtenerPorIdAsync(creado.CasoId)).Value!.EsSentenciaJudicial);
            Assert.False((await servicioCasos.ObtenerPorIdAsync(escenario.OriginalId)).Value!.EsSentenciaJudicial);
            var listado = await servicioCasos.BuscarAsync(new Application.Features.Casos.Requests.BuscarCasosRequest { Busqueda = _cobros.Marca });
            Assert.Equal(
                new[] { (escenario.OriginalId, false), (creado.CasoId, true) }.Order(),
                listado.Items.Select(x => (x.CasoId, x.EsSentenciaJudicial)).Order()
            );
        }
        Assert.Contains(creado.Expediente.Casos, x => x.CasoId == creado.CasoId && x.EsSentenciaJudicial);
        Assert.Contains(creado.Expediente.Casos, x => x.CasoId == escenario.OriginalId && !x.EsSentenciaJudicial);

        await using (var db = _base.CrearContexto())
        {
            var caso = await db.Casos.AsNoTracking().Include(x => x.Clientes).Include(x => x.Expedientes)
                .SingleAsync(x => x.CasoId == creado.CasoId);
            Assert.Equal(new[] { escenario.ExpedienteId }, caso.Expedientes.Select(x => x.ExpedienteId));
            Assert.Single(caso.Clientes, x => x.EsPrincipal);

            var pagina = await Cobros.Servicio(db, "consulta").BuscarAsync(new Application.Features.Cobro.Requests.BuscarCobroRequest { Busqueda = _cobros.Marca });
            Assert.Equal(creado.CasoId, Assert.Single(pagina.Items).CasoId);
        }

        // El borrador ahora informa el existente, y un segundo alta es 409 con su id.
        Assert.Equal(creado.CasoId, (await BorradorAsync(escenario.ExpedienteId)).AdministrativoCobroExistenteId);
        var repetido = await CrearAsync(escenario.ExpedienteId, Pedido(borrador));
        var error = Assert.IsType<AdministrativoCobroExistenteError>(Assert.Single(repetido.Errors));
        Assert.Equal(creado.CasoId, error.CasoId);
        Assert.Equal(CobroErrors.AdministrativoCobroExistente.Code, error.Code);
    }

    [FactConBase]
    public async Task Altas_simultaneas_crean_un_solo_administrativo()
    {
        var escenario = await _cobros.CrearAsync("simultaneas", conSentencia: false);
        var borrador = await BorradorAsync(escenario.ExpedienteId);
        var largada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tareas = Enumerable.Range(0, 5).Select(async _ =>
        {
            await largada.Task;
            return await CrearAsync(escenario.ExpedienteId, Pedido(borrador));
        }).ToArray();
        largada.SetResult();

        var resultados = await Task.WhenAll(tareas).WaitAsync(TimeSpan.FromSeconds(30));

        var creado = Assert.Single(resultados, x => x.IsSuccess).Value!;
        Assert.All(
            resultados.Where(x => x.IsFailure),
            x => Assert.Equal(creado.CasoId, Assert.IsType<AdministrativoCobroExistenteError>(Assert.Single(x.Errors)).CasoId)
        );
        await using var db = _base.CrearContexto();
        Assert.Equal(1, await db.Casos.CountAsync(x => x.Titulo.StartsWith(_cobros.Marca) && x.TipoExpedienteAdministrativoId == borrador.TipoExpedienteAdministrativoId));
    }

    [FactConBase]
    public async Task Rechazos_no_dejan_administrativos_sueltos()
    {
        var escenario = await _cobros.CrearAsync("rechazos", conSentencia: false);
        var borrador = await BorradorAsync(escenario.ExpedienteId);

        // Otro tipo de administrativo.
        var otroTipo = Pedido(borrador);
        await using (var db = _base.CrearContexto())
        {
            otroTipo.TipoExpedienteAdministrativoId = await db.TiposExpedienteAdministrativo
                .Where(x => x.Codigo == null).Select(x => (long?)x.TipoExpedienteAdministrativoId).FirstOrDefaultAsync() ?? -1;
        }

        Assert.Equal(CobroErrors.TipoAdministrativoNoPermitido, Assert.Single((await CrearAsync(escenario.ExpedienteId, otroTipo)).Errors));

        // Una validación de POST /api/casos (cliente inexistente) se respeta y no queda nada.
        var clienteInexistente = Pedido(borrador);
        clienteInexistente.Clientes = new[]
        {
            new CasoClienteRequest { ClienteId = -1, EsPrincipal = true, TipoParticipacion = TipoParticipacionCliente.Titular },
        };
        Assert.True((await CrearAsync(escenario.ExpedienteId, clienteInexistente)).IsFailure);

        Assert.Equal(CobroErrors.JudicialNoEncontrado, Assert.Single((await CrearAsync(-1, Pedido(borrador))).Errors));

        await using (var db = _base.CrearContexto())
        {
            await db.Expedientes.Where(x => x.ExpedienteId == escenario.ExpedienteId)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Activo, false));
        }

        Assert.Equal(CobroErrors.JudicialInactivo, Assert.Single((await CrearAsync(escenario.ExpedienteId, Pedido(borrador))).Errors));

        await using (var db = _base.CrearContexto())
        {
            Assert.Equal(1, await db.Casos.CountAsync(x => x.Titulo.StartsWith(_cobros.Marca)));
            Assert.Equal(1, await db.CasosExpedientes.CountAsync(x => x.ExpedienteId == escenario.ExpedienteId));
        }
    }

    private CrearCasoRequest Pedido(BorradorAdministrativoCobroResponse borrador, string? titulo = null) => new()
    {
        Titulo = titulo ?? $"{_cobros.Marca} {borrador.Titulo}",
        FaseInterna = "COBRO",
        NumeroExpedienteAnses = borrador.NumeroExpedienteAnses,
        NumeroBeneficio = borrador.NumeroBeneficio,
        TipoBeneficioId = borrador.TipoBeneficioId,
        TipoExpedienteAdministrativoId = borrador.TipoExpedienteAdministrativoId,
        Clientes = borrador.Clientes.Select(x => new CasoClienteRequest
        {
            ClienteId = x.ClienteId, TipoParticipacion = x.TipoParticipacion, EsPrincipal = x.EsPrincipal,
        }).ToArray(),
    };

    private async Task<BorradorAdministrativoCobroResponse> BorradorAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        var result = await Cobros.Servicio(db, "consulta").ObtenerBorradorAsync(expedienteId);
        Assert.True(result.IsSuccess);
        return result.Value!;
    }

    private async Task<Result<AdministrativoCobroCreadoResponse>> CrearAsync(long expedienteId, CrearCasoRequest pedido)
    {
        await using var db = _base.CrearContexto();
        return await Cobros.Servicio(db, "editor").CrearAdministrativoAsync(expedienteId, pedido);
    }
}
