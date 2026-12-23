using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Responses;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.Cobro;

// GET /api/cobro: una fila por administrativo, con sus judiciales y sus envíos.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class ListadoCobroTests : IAsyncLifetime
{
    private readonly BaseAislada _base;
    private readonly Cobros _cobros;

    public ListadoCobroTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
        _cobros = new Cobros(baseAislada, "LISTADO");
    }

    private static DateOnly Hoy => Cobros.Hoy;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _cobros.LimpiarAsync();

    [FactConBase]
    public async Task Sentencia_aparece_sin_judicial_ni_envio_y_el_original_no_aparece()
    {
        var sinEnvio = await _cobros.CrearAsync("sin envio");
        var sinJudicial = await CrearSentenciaSueltaAsync("sin judicial");
        var sinSentencia = await _cobros.CrearAsync("sin sentencia", conSentencia: false);

        var filas = await BuscarAsync();

        Assert.Equal(new[] { sinEnvio.SentenciaId, sinJudicial }.Order(), filas.Select(x => x.CasoId).Order());
        Assert.DoesNotContain(filas, x => x.CasoId == sinEnvio.OriginalId || x.CasoId == sinSentencia.OriginalId);

        var suelta = filas.Single(x => x.CasoId == sinJudicial);
        Assert.Empty(suelta.Judiciales);
        Assert.True(suelta.EsSentenciaJudicial);
        Assert.Null(suelta.ProximoVencimiento);
        Assert.Equal(0, suelta.CantidadEnviosVigentes);

        var judicial = Assert.Single(filas.Single(x => x.CasoId == sinEnvio.SentenciaId).Judiciales);
        Assert.Empty(judicial.Envios);
        Assert.True(judicial.Vinculado);
    }

    [FactConBase]
    public async Task Judicial_compartido_aparece_una_vez_en_la_fila_del_administrativo_de_cobro()
    {
        var escenario = await _cobros.CrearAsync("compartido", clientes: 2);
        var envio = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-5), plazo: 30);

        var fila = Assert.Single(await BuscarAsync());

        Assert.Equal(escenario.SentenciaId, fila.CasoId);
        var judicial = Assert.Single(fila.Judiciales);
        Assert.Equal(escenario.ExpedienteId, judicial.ExpedienteId);
        var otro = Assert.Single(judicial.OtrosCasos);
        Assert.Equal((escenario.OriginalId, false), (otro.CasoId, otro.EsSentenciaJudicial));
        Assert.Equal(envio.EnvioCobroExpedienteId, Assert.Single(judicial.Envios).EnvioCobroExpedienteId);
        Assert.Equal((1, envio.FechaVencimiento, false), (fila.CantidadEnviosVigentes, fila.ProximoVencimiento, fila.TieneVencidos));
    }

    [FactConBase]
    public async Task Agrupa_varios_judiciales_con_sus_envios_del_mas_reciente_al_mas_antiguo()
    {
        var escenario = await _cobros.CrearAsync("varios");
        var segundo = await VincularOtroJudicialAsync(escenario.SentenciaId, "varios b");
        // 10 días judiciales desde hace 40 días: ya vencido.
        var viejo = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-40), plazo: 10);
        var nuevo = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-2), plazo: 30);
        var delSegundo = (await _cobros.RegistrarAsync(escenario.SentenciaId, segundo, Hoy.AddDays(-1), 10, TipoDiasPlazoCobro.Corridos)).Value.Envio;

        var fila = Assert.Single(await BuscarAsync());

        Assert.Equal(2, fila.Judiciales.Count);
        Assert.Equal(
            new[] { nuevo.EnvioCobroExpedienteId, viejo.EnvioCobroExpedienteId },
            fila.Judiciales.Single(x => x.ExpedienteId == escenario.ExpedienteId).Envios.Select(x => x.EnvioCobroExpedienteId)
        );
        Assert.Equal(delSegundo.EnvioCobroExpedienteId, Assert.Single(fila.Judiciales.Single(x => x.ExpedienteId == segundo).Envios).EnvioCobroExpedienteId);
        Assert.Equal(3, fila.CantidadEnviosVigentes);
        Assert.True(fila.TieneVencidos);
        Assert.Equal(viejo.FechaVencimiento, fila.ProximoVencimiento);
    }

    [FactConBase]
    public async Task Historicos_se_ven_solo_si_se_piden()
    {
        var escenario = await _cobros.CrearAsync("historicos");
        var vigente = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-1), plazo: 30);
        var anulado = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-2), plazo: 30);
        await using (var db = _base.CrearContexto())
        {
            await Cobros.Servicio(db, "ana").AnularEnvioAsync(anulado.EnvioCobroExpedienteId, new AnularEnvioCobroRequest());
        }

        // Un retirado anterior a la migración, atribuido al administrativo original.
        var migrado = await _cobros.CrearAsync("historicos migrado");
        var retirado = await _cobros.RegistrarOkAsync(migrado, Hoy.AddYears(-1));
        await _cobros.ConvertirEnHistoricoRetiradoAsync(retirado.EnvioCobroExpedienteId);
        await MoverEnvioAsync(retirado.EnvioCobroExpedienteId, migrado.OriginalId);

        var sinHistoricos = await BuscarAsync();
        Assert.Equal(new[] { escenario.SentenciaId, migrado.SentenciaId }.Order(), sinHistoricos.Select(x => x.CasoId).Order());
        Assert.Equal(
            vigente.EnvioCobroExpedienteId,
            Assert.Single(Assert.Single(sinHistoricos.Single(x => x.CasoId == escenario.SentenciaId).Judiciales).Envios).EnvioCobroExpedienteId
        );

        var conHistoricos = await BuscarAsync(incluirHistoricos: true);
        Assert.Equal(
            new[] { escenario.SentenciaId, migrado.SentenciaId, migrado.OriginalId }.Order(),
            conHistoricos.Select(x => x.CasoId).Order()
        );
        var fila = conHistoricos.Single(x => x.CasoId == escenario.SentenciaId);
        Assert.Equal(
            new[] { (vigente.EnvioCobroExpedienteId, EstadoEnvioCobro.Vigente), (anulado.EnvioCobroExpedienteId, EstadoEnvioCobro.Anulado) },
            Assert.Single(fila.Judiciales).Envios.Select(x => (x.EnvioCobroExpedienteId, x.Estado))
        );
        Assert.Equal(1, fila.CantidadEnviosVigentes);

        var original = conHistoricos.Single(x => x.CasoId == migrado.OriginalId);
        Assert.False(original.EsSentenciaJudicial);
        var envio = Assert.Single(Assert.Single(original.Judiciales).Envios);
        Assert.Equal((EstadoEnvioCobro.Retirado, true, (object?)null), (envio.Estado, envio.Retirado, (object?)envio.Plazo));
        Assert.Equal((0, (DateOnly?)null, false), (original.CantidadEnviosVigentes, original.ProximoVencimiento, original.TieneVencidos));
    }

    [FactConBase]
    public async Task Filtros_orden_y_paginacion()
    {
        var vencido = await _cobros.CrearAsync("a vencido");
        await _cobros.RegistrarOkAsync(vencido, Hoy.AddYears(-1));
        var proximo = await _cobros.CrearAsync("b proximo");
        await _cobros.RegistrarOkAsync(proximo, Hoy, plazo: 10);
        var lejano = await _cobros.CrearAsync("c lejano");
        await _cobros.RegistrarOkAsync(lejano, Hoy, plazo: 200);
        var sinEnvio = await _cobros.CrearAsync("d sin envio");
        var baja = await _cobros.CrearAsync("e baja");
        await using (var db = _base.CrearContexto())
        {
            await db.Casos.Where(x => x.CasoId == baja.SentenciaId).ExecuteUpdateAsync(x => x.SetProperty(c => c.Activo, false));
        }

        // Por vencimiento más próximo; los que no tienen seguimiento abierto al final.
        var orden = new[] { vencido.SentenciaId, proximo.SentenciaId, lejano.SentenciaId, sinEnvio.SentenciaId };
        Assert.Equal(orden, (await BuscarAsync()).Select(x => x.CasoId));
        Assert.Equal(new[] { vencido.SentenciaId }, (await BuscarAsync(vencido: true)).Select(x => x.CasoId));
        Assert.Equal(orden[1..], (await BuscarAsync(vencido: false)).Select(x => x.CasoId));
        Assert.Contains(baja.SentenciaId, (await BuscarAsync(soloActivos: false)).Select(x => x.CasoId));

        var paginas = new List<long>();
        for (var page = 1; page <= 3; page++)
        {
            await using var db = _base.CrearContexto();
            var pagina = await Cobros.Servicio(db, "consulta").BuscarAsync(new BuscarCobroRequest
            {
                Busqueda = _cobros.Marca, Page = page, PageSize = 3,
            });
            Assert.Equal(4, pagina.TotalItems);
            paginas.AddRange(pagina.Items.Select(x => x.CasoId));
        }

        Assert.Equal(orden, paginas);
    }

    [FactConBase]
    public async Task Busca_por_clientes_judiciales_y_datos_del_administrativo()
    {
        var escenario = await _cobros.CrearAsync("busqueda");
        await _cobros.CrearAsync("busqueda otro");
        await using (var db = _base.CrearContexto())
        {
            var sentencia = await db.Casos.Include(x => x.Clientes).SingleAsync(x => x.CasoId == escenario.SentenciaId);
            var cliente = await db.CasosClientes.Where(x => x.CasoId == escenario.OriginalId).Select(x => x.ClienteId).FirstAsync();
            var sufijo = _cobros.Marca[^8..];
            var dni = $"D{sufijo}";
            var numero = $"N-{sufijo}";
            sentencia.NumeroExpedienteAnses = $"ANSES-{sufijo}";
            sentencia.Clientes.Add(new CasoCliente { ClienteId = cliente, EsPrincipal = true, TipoParticipacion = TipoParticipacionCliente.Titular });
            await db.Clientes.Where(x => x.ClienteId == cliente).ExecuteUpdateAsync(x => x.SetProperty(c => c.Dni, dni));
            await db.Expedientes.Where(x => x.ExpedienteId == escenario.ExpedienteId)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.NumeroExpediente, numero));
            await db.SaveChangesAsync();
        }

        foreach (var termino in new[]
        {
            $"ANSES-{_cobros.Marca[^8..]}", $"D{_cobros.Marca[^8..]}", $"N-{_cobros.Marca[^8..]}",
            $"{_cobros.Marca} busqueda judicial", $"{_cobros.Marca} busqueda sentencia",
        })
        {
            await using var db = _base.CrearContexto();
            var pagina = await Cobros.Servicio(db, "consulta").BuscarAsync(new BuscarCobroRequest { Busqueda = termino });
            Assert.Equal(escenario.SentenciaId, Assert.Single(pagina.Items).CasoId);
        }

        var fila = Assert.Single(await BuscarAsync(), x => x.CasoId == escenario.SentenciaId);
        var principal = Assert.Single(fila.Clientes);
        Assert.Equal(principal.ClienteId, fila.ClientePrincipalId);
        Assert.Equal(TipoParticipacionCliente.Titular, principal.TipoParticipacion);
    }

    [FactConBase]
    public async Task Envio_en_un_judicial_desvinculado_sigue_visible_y_marcado()
    {
        var escenario = await _cobros.CrearAsync("desvinculado");
        var envio = await _cobros.RegistrarOkAsync(escenario, Hoy, plazo: 30);
        await using (var db = _base.CrearContexto())
        {
            await db.CasosExpedientes
                .Where(x => x.CasoId == escenario.SentenciaId && x.ExpedienteId == escenario.ExpedienteId)
                .ExecuteDeleteAsync();
        }

        var judicial = Assert.Single(Assert.Single(await BuscarAsync()).Judiciales);
        Assert.False(judicial.Vinculado);
        Assert.Equal(envio.EnvioCobroExpedienteId, Assert.Single(judicial.Envios).EnvioCobroExpedienteId);
    }

    private async Task<AdministrativoCobroResponse[]> BuscarAsync(
        bool incluirHistoricos = false,
        bool? vencido = null,
        bool soloActivos = true
    )
    {
        await using var db = _base.CrearContexto();
        var pagina = await Cobros.Servicio(db, "consulta").BuscarAsync(new BuscarCobroRequest
        {
            Busqueda = _cobros.Marca, IncluirHistoricos = incluirHistoricos, SeguimientoVencido = vencido,
            SoloActivos = soloActivos, PageSize = 100,
        });
        Assert.Equal(pagina.Items.Count, pagina.TotalItems);
        return pagina.Items.ToArray();
    }

    private async Task<long> CrearSentenciaSueltaAsync(string nombre)
    {
        await using var db = _base.CrearContexto();
        var caso = new Caso
        {
            Titulo = $"{_cobros.Marca} {nombre}", FaseInterna = "PRUEBA", FechaCreacion = DateTime.UtcNow, Activo = true,
            TipoExpedienteAdministrativoId = await _cobros.TipoSentenciaIdAsync(),
        };
        db.Add(caso);
        await db.SaveChangesAsync();
        return caso.CasoId;
    }

    private async Task<long> VincularOtroJudicialAsync(long casoId, string nombre)
    {
        await using var db = _base.CrearContexto();
        var expediente = new Expediente
        {
            Caratula = $"{_cobros.Marca} {nombre}", TipoExpediente = TipoExpediente.Principal, Activo = true,
            FechaCreacion = DateTime.UtcNow, UsuarioCreacion = "test",
        };
        expediente.Casos.Add(new CasoExpediente { CasoId = casoId, Expediente = expediente });
        db.Add(expediente);
        await db.SaveChangesAsync();
        return expediente.ExpedienteId;
    }

    private async Task MoverEnvioAsync(long envioId, long casoId)
    {
        await using var db = _base.CrearContexto();
        await db.EnviosCobroExpedientes.Where(x => x.EnvioCobroExpedienteId == envioId)
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.CasoId, casoId));
    }
}
