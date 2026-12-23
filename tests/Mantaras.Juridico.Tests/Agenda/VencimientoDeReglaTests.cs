using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.Cobro;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Mantaras.Juridico.Tests.Agenda;

// Entradas generadas por una regla, incluido el seguimiento de cobro: no pueden perder el
// vencimiento, y las que ya lo perdieron no rompen las consultas. Con la opción apagada.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class VencimientoDeReglaTests : IAsyncLifetime
{
    private const string CodigoError = "Agenda.FechaVencimientoObligatoria";

    private readonly BaseAislada _base;
    private readonly string _marca = "VENC " + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    private JuridicoDbContext _db = null!;
    private IDbContextTransaction _tx = null!;
    private AgendaService _agenda = null!;
    private ReglasVencimientoService _reglas = null!;
    private ExpedientesService _expedientes = null!;

    public VencimientoDeReglaTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

    public async Task InitializeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        _db = _base.CrearContexto();
        _tx = await _db.Database.BeginTransactionAsync();

        var usuario = new UsuarioFalso();
        var agendaRepo = new AgendaRepository(_db);
        _agenda = new AgendaService(agendaRepo, usuario, new AgendaOptions());
        _reglas = new ReglasVencimientoService(agendaRepo, usuario);
        _expedientes = new ExpedientesService(
            new ExpedienteRepository(_db), new CasoRepository(_db), new JuzgadoRepository(_db), _reglas, usuario
        );
    }

    public async Task DisposeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await _tx.RollbackAsync();
        await _tx.DisposeAsync();
        await _db.DisposeAsync();
    }

    private static DateOnly Hoy => CriteriosAgenda.Hoy();

    private async Task<(long ReglaId, AplicarReglaVencimientoRequest Pedido, long EntradaId)> AplicarReglaAsync()
    {
        var regla = new ReglaVencimiento
        {
            TipoEntrada = new TipoEntradaAgenda { Nombre = $"{_marca} CATEGORIA", FechaCreacion = DateTime.UtcNow, Activo = true },
            Nombre = $"{_marca} REGLA", CantidadDias = 10, TipoComputo = TipoComputoPlazo.DiasCorridos,
            FechaCreacion = DateTime.UtcNow, Activo = true,
        };
        _db.Add(regla);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var pedido = new AplicarReglaVencimientoRequest
        {
            FechaBase = Hoy, OrigenFechaBase = OrigenFechaBaseAgenda.Manual, ClaveIdempotencia = _marca,
        };
        var result = await _reglas.AplicarAsync(regla.ReglaVencimientoId, pedido);
        Assert.True(result.IsSuccess);
        return (regla.ReglaVencimientoId, pedido, result.Value!.Entrada.EntradaAgendaId);
    }

    // Envío registrado en un administrativo SENTENCIA JUDICIAL, dentro de la transacción de la prueba.
    private async Task<(long ExpedienteId, long CasoId, long EntradaId)> CrearCobroAsync(string nombre)
    {
        var tipoSentencia = await _db.TiposExpedienteAdministrativo
            .Where(x => x.Codigo == TipoExpedienteAdministrativo.CodigoSentenciaJudicial)
            .Select(x => x.TipoExpedienteAdministrativoId)
            .SingleAsync();
        var caso = new Caso
        {
            Titulo = $"{_marca} {nombre}", FaseInterna = "PRUEBA", FechaCreacion = DateTime.UtcNow, Activo = true,
            TipoExpedienteAdministrativoId = tipoSentencia,
        };
        var expediente = new Expediente
        {
            Caratula = $"{_marca} {nombre}", TipoExpediente = TipoExpediente.Principal, Activo = true,
            FechaCreacion = DateTime.UtcNow, UsuarioCreacion = "test",
        };
        expediente.Casos.Add(new CasoExpediente { Caso = caso, Expediente = expediente });
        _db.Add(expediente);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var result = await RegistrarEnvioAsync(caso.CasoId, expediente.ExpedienteId, $"{_marca} {nombre}");
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return (expediente.ExpedienteId, caso.CasoId, result.Value.Envio.EntradaAgendaId);
    }

    private Task<Application.Common.Results.Result<(Application.Features.Expedientes.Responses.EnvioCobroResponse Envio, bool Creado)>>
        RegistrarEnvioAsync(long casoId, long expedienteId, string clave)
    {
        _db.ChangeTracker.Clear();
        return Cobros.Servicio(_db, "pruebas-carga-simple").RegistrarEnvioAsync(casoId, new RegistrarEnvioCobroAdministrativoRequest
        {
            ExpedienteId = expedienteId, TipoDocumento = TipoDocumentoCobro.Cedula, FechaEnvio = Hoy,
            PlazoCantidad = 120, TipoDias = TipoDiasPlazoCobro.Judiciales, ClaveSolicitud = clave,
        });
    }

    private static ActualizarExpedienteRequest PedidoExpediente(long casoId, string caratula, bool conEnvio) => new()
    {
        CasoIds = new[] { casoId }, TipoExpediente = TipoExpediente.Principal, Caratula = caratula,
        EnvioCobro = conEnvio
            ? new RegistrarEnvioCobroRequest { TipoDocumento = TipoDocumentoCobro.Cedula, FechaEnvio = Hoy }
            : null,
    };

    private async Task<GuardarEntradaAgendaRequest> PedidoEdicionAsync(long entradaId)
    {
        _db.ChangeTracker.Clear();
        var entrada = await _db.EntradasAgenda.AsNoTracking().SingleAsync(x => x.EntradaAgendaId == entradaId);
        return new GuardarEntradaAgendaRequest
        {
            TipoEntradaAgendaId = entrada.TipoEntradaAgendaId, Titulo = entrada.Titulo, Prioridad = entrada.Prioridad,
            FechaInicio = entrada.FechaInicio, HoraInicio = entrada.HoraInicio,
            FechaVencimiento = entrada.FechaVencimiento, HoraVencimiento = entrada.HoraVencimiento,
        };
    }

    // Deja la entrada como podía quedar antes de que la edición lo impidiera.
    private async Task QuitarVencimientoEnLaBaseAsync(long entradaId, DateOnly inicio, DateOnly? fin = null)
    {
        await _db.EntradasAgenda.Where(x => x.EntradaAgendaId == entradaId).ExecuteUpdateAsync(x => x
            .SetProperty(e => e.FechaVencimiento, (DateOnly?)null)
            .SetProperty(e => e.HoraVencimiento, (TimeOnly?)null)
            .SetProperty(e => e.FechaInicio, inicio)
            .SetProperty(e => e.FechaFin, fin));
        _db.ChangeTracker.Clear();
    }

    private async Task<long[]> CobroAsync(bool? vencido = null)
    {
        _db.ChangeTracker.Clear();
        var pagina = await Cobros.Servicio(_db, "consulta").BuscarAsync(new BuscarCobroRequest
        {
            Busqueda = _marca, SeguimientoVencido = vencido, PageSize = 100,
        });
        Assert.Equal(pagina.Items.Count, pagina.TotalItems);
        Assert.All(pagina.Items, x => Assert.True(vencido is null || x.TieneVencidos == vencido));
        Assert.All(pagina.Items, x => Assert.Equal(
            x.TieneVencidos, x.Judiciales.SelectMany(j => j.Envios).Any(e => e.SeguimientoVencido)
        ));
        return pagina.Items.Select(x => Assert.Single(x.Judiciales).ExpedienteId).ToArray();
    }

    [FactConBase]
    public async Task No_se_puede_quitar_solo_el_vencimiento_de_una_regla_ni_de_un_cobro()
    {
        var regla = await AplicarReglaAsync();
        var cobro = await CrearCobroAsync("cobro");

        foreach (var id in new[] { regla.EntradaId, cobro.EntradaId })
        {
            var pedido = await PedidoEdicionAsync(id);
            var vencimiento = pedido.FechaVencimiento;
            Assert.NotNull(vencimiento);
            pedido.FechaVencimiento = null;
            pedido.HoraVencimiento = null;

            var result = await _agenda.ActualizarAsync(id, pedido);

            Assert.Equal(CodigoError, Assert.Single(result.Errors).Code);
            Assert.Equal(vencimiento, (await PedidoEdicionAsync(id)).FechaVencimiento);

            // Cambiarlo por otra fecha sigue permitido.
            pedido.FechaVencimiento = vencimiento.Value.AddDays(1);
            Assert.True((await _agenda.ActualizarAsync(id, pedido)).IsSuccess);
            Assert.Equal(vencimiento.Value.AddDays(1), (await PedidoEdicionAsync(id)).FechaVencimiento);
        }
    }

    [FactConBase]
    public async Task Una_entrada_manual_puede_quedar_sin_vencimiento()
    {
        var categoria = new TipoEntradaAgenda { Nombre = $"{_marca} MANUAL", FechaCreacion = DateTime.UtcNow, Activo = true };
        _db.Add(categoria);
        await _db.SaveChangesAsync();
        var pedido = new GuardarEntradaAgendaRequest
        {
            TipoEntradaAgendaId = categoria.TipoEntradaAgendaId, Titulo = _marca, FechaInicio = Hoy, FechaVencimiento = Hoy,
        };
        var id = (await _agenda.CrearVencimientoManualAsync(pedido)).Value!.EntradaAgendaId;

        pedido.FechaVencimiento = null;
        _db.ChangeTracker.Clear();

        Assert.True((await _agenda.ActualizarAsync(id, pedido)).IsSuccess);
    }

    [FactConBase]
    public async Task Regla_que_ya_perdio_el_vencimiento_se_puede_reintentar_editar_y_reparar()
    {
        var (reglaId, pedidoRegla, id) = await AplicarReglaAsync();
        await QuitarVencimientoEnLaBaseAsync(id, Hoy.AddDays(5));

        var reintento = await _reglas.AplicarAsync(reglaId, pedidoRegla);
        Assert.Equal(id, reintento.Value!.Entrada.EntradaAgendaId);
        Assert.Equal(Hoy.AddDays(5), reintento.Value.FechaCalculada);
        Assert.Null(reintento.Value.Entrada.FechaVencimiento);

        // No se obliga a inventar una fecha para cambiar otro dato.
        var pedido = await PedidoEdicionAsync(id);
        pedido.Titulo = $"{_marca} editada";
        Assert.True((await _agenda.ActualizarAsync(id, pedido)).IsSuccess);

        pedido.FechaVencimiento = Hoy.AddDays(8);
        _db.ChangeTracker.Clear();
        Assert.True((await _agenda.ActualizarAsync(id, pedido)).IsSuccess);

        // Una vez reparada, tampoco se puede volver a quitar.
        pedido = await PedidoEdicionAsync(id);
        Assert.Equal(Hoy.AddDays(8), pedido.FechaVencimiento);
        pedido.FechaVencimiento = null;
        Assert.Equal(CodigoError, Assert.Single((await _agenda.ActualizarAsync(id, pedido)).Errors).Code);
    }

    [FactConBase]
    public async Task Cobro_que_ya_perdio_el_vencimiento_no_rompe_las_consultas_ni_la_edicion()
    {
        var sano = await CrearCobroAsync("sano");
        var afectado = await CrearCobroAsync("afectado");
        await QuitarVencimientoEnLaBaseAsync(afectado.EntradaId, Hoy.AddDays(-1));

        var detalle = (await _expedientes.ObtenerPorIdAsync(afectado.ExpedienteId)).Value!.EnvioCobro!;
        Assert.Null(detalle.FechaVencimiento);
        Assert.Equal((Hoy.AddDays(-1), -1, true), (detalle.FechaSeguimiento, detalle.DiasParaSeguimiento, detalle.SeguimientoVencido));

        var listado = await _expedientes.BuscarAsync(new BuscarExpedientesRequest { Busqueda = _marca, PageSize = 100 });
        Assert.Equal(2, listado.Items.Count);
        Assert.Null(listado.Items.Single(x => x.ExpedienteId == afectado.ExpedienteId).EnvioCobro!.FechaVencimiento);
        var envioSano = listado.Items.Single(x => x.ExpedienteId == sano.ExpedienteId).EnvioCobro!;
        Assert.NotNull(envioSano.FechaVencimiento);
        Assert.Equal(envioSano.FechaSeguimiento, envioSano.FechaVencimiento);

        // El orden y los filtros usan la misma fecha que la respuesta.
        Assert.Equal(new[] { afectado.ExpedienteId, sano.ExpedienteId }, await CobroAsync());
        Assert.Equal(new[] { afectado.ExpedienteId }, await CobroAsync(vencido: true));
        Assert.Equal(new[] { sano.ExpedienteId }, await CobroAsync(vencido: false));

        await QuitarVencimientoEnLaBaseAsync(afectado.EntradaId, Hoy.AddDays(-5), fin: Hoy);
        Assert.Empty(await CobroAsync(vencido: true));
        Assert.Equal(new[] { afectado.ExpedienteId, sano.ExpedienteId }, await CobroAsync(vencido: false));

        _db.ChangeTracker.Clear();
        var edicion = await _expedientes.ActualizarAsync(
            afectado.ExpedienteId, PedidoExpediente(afectado.CasoId, $"{_marca} editada", conEnvio: false));
        Assert.Equal($"{_marca} editada", edicion.Value!.Caratula);
        Assert.Equal(Hoy, edicion.Value.EnvioCobro!.FechaSeguimiento);
        Assert.Null(edicion.Value.EnvioCobro.FechaVencimiento);

        // Contrato anterior: el mismo envío por el judicial (PUT con envioCobro) no crea otro seguimiento.
        _db.ChangeTracker.Clear();
        var desdeJudicial = await _expedientes.ActualizarAsync(
            afectado.ExpedienteId, PedidoExpediente(afectado.CasoId, $"{_marca} editada", conEnvio: true));
        Assert.Equal(afectado.EntradaId, desdeJudicial.Value!.EnvioCobro!.EntradaAgendaId);

        // Repetir el mismo envío no crea otro seguimiento.
        var reintento = await RegistrarEnvioAsync(afectado.CasoId, afectado.ExpedienteId, $"{_marca} afectado");
        Assert.False(reintento.Value.Creado);
        Assert.Equal(afectado.EntradaId, reintento.Value.Envio.EntradaAgendaId);

        // Cuando el estudio carga el vencimiento, la respuesta deja de usar la de respaldo.
        var pedido = await PedidoEdicionAsync(afectado.EntradaId);
        pedido.FechaVencimiento = Hoy.AddDays(3);
        Assert.True((await _agenda.ActualizarAsync(afectado.EntradaId, pedido)).IsSuccess);
        _db.ChangeTracker.Clear();
        var reparado = (await _expedientes.ObtenerPorIdAsync(afectado.ExpedienteId)).Value!.EnvioCobro!;
        Assert.Equal(Hoy.AddDays(3), reparado.FechaVencimiento);
        Assert.Equal(Hoy.AddDays(3), reparado.FechaSeguimiento);
    }

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "pruebas-carga-simple";
    }
}
