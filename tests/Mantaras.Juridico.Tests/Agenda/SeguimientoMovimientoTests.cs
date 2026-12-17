using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Features.Observaciones.Requests;
using Mantaras.Juridico.Application.Features.Observaciones.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.Agenda;

[Collection(ColeccionBaseAislada.Nombre)]
public sealed class SeguimientoMovimientoTests(BaseAislada aislada)
{
    private sealed class Autor : ICurrentUserService
    {
        public long? UsuarioId => 42;
        public string Usuario => "autor";
    }

    private static ObservacionesService Servicio(JuridicoDbContext db) => new(
        new ObservacionRepository(db), new ClienteRepository(db), new CasoRepository(db),
        new ExpedienteRepository(db), new AgendaRepository(db), new Autor());

    private static async Task<(Caso, Expediente, CrearObservacionRequest)> Datos(JuridicoDbContext db)
    {
        var marca = Guid.NewGuid().ToString();
        var caso = new Caso { Titulo = marca, FechaCreacion = DateTime.UtcNow };
        var exp = new Expediente { Caratula = marca, FechaCreacion = DateTime.UtcNow };
        var tipo = new TipoEntradaAgenda { Nombre = marca, FechaCreacion = DateTime.UtcNow };
        tipo.RecordatoriosPredeterminados.Add(new()
        {
            BaseCalculo = BaseCalculoRecordatorioAgenda.Inicio, MinutosAnticipacion = 60,
            FechaCreacion = DateTime.UtcNow
        });
        db.AddRange(caso, exp, tipo);
        await db.SaveChangesAsync();
        return (caso, exp, new CrearObservacionRequest
        {
            Texto = marca, FechaMovimiento = new(2020, 1, 1),
            Seguimiento = new()
            {
                TipoEntradaAgendaId = tipo.TipoEntradaAgendaId, Titulo = marca,
                ClaveIdempotencia = Guid.NewGuid(), FechaExacta = new(2021, 1, 2),
                FechaConfirmada = new(2021, 1, 2),
                Aviso = new() { BaseCalculo = BaseCalculoRecordatorioAgenda.Vencimiento, MinutosAnticipacion = 60 }
            }
        });
    }

    [FactConBase]
    public async Task Exacta_Y_Alta_Anterior()
    {
        await using var db = aislada.CrearContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        var (caso, exp, req) = await Datos(db);
        var servicio = Servicio(db);
        var simple = await servicio.CrearParaCasoAsync(caso.CasoId, new() { Texto = "simple" });
        Assert.True(simple.IsSuccess);
        Assert.Null(simple.Value!.Seguimiento);
        Assert.False(await db.EntradasAgenda.AnyAsync(x => x.ObservacionOrigenId == simple.Value.ObservacionId));
        Assert.True((await servicio.CrearParaClienteAsync(1, req)).IsFailure);
        var alta = (await servicio.CrearParaCasoAsync(caso.CasoId, req)).Value!;
        Assert.Equal(req.FechaMovimiento, alta.FechaMovimiento);
        Assert.Equal("autor", alta.UsuarioCreacion);
        Assert.True(alta.FechaCreacion > new DateTime(2021, 1, 2));
        Assert.Contains("SeguimientoVencido", alta.Seguimiento!.AdvertenciasFechas);
        Assert.Contains("MovimientoRetroactivo", alta.Seguimiento.AdvertenciasFechas);
        Assert.False(alta.Seguimiento.AvisoManualCreado);
        Assert.Equal(1, alta.Seguimiento.AvisosAutomaticos);
        var entrada = await db.EntradasAgenda.AsNoTracking().Include(x => x.Casos)
            .Include(x => x.Recordatorios).SingleAsync(x => x.ObservacionOrigenId == alta.ObservacionId);
        Assert.Equal(caso.CasoId, Assert.Single(entrada.Casos).CasoId);
        Assert.Equal(OrigenRecordatorioAgenda.Categoria, Assert.Single(entrada.Recordatorios).Origen);
        Assert.Equal(req.Seguimiento!.FechaExacta, entrada.FechaVencimiento);
        Assert.Equal(ClaseEntradaAgenda.Tarea, entrada.Clase);
        Assert.Equal(EstadoEntradaAgenda.Pendiente, entrada.Estado);
        req.Seguimiento.ClaveIdempotencia = Guid.NewGuid();
        req.Seguimiento.Aviso!.MinutosAnticipacion = 15;
        var judicial = (await servicio.CrearParaExpedienteAsync(exp.ExpedienteId, req)).Value!;
        Assert.True(judicial.Seguimiento!.AvisoManualCreado);
        var tarea = await db.EntradasAgenda.AsNoTracking().Include(x => x.Expedientes)
            .Include(x => x.Recordatorios).SingleAsync(x => x.ObservacionOrigenId == judicial.ObservacionId);
        Assert.Equal(exp.ExpedienteId, Assert.Single(tarea.Expedientes).ExpedienteId);
        Assert.Equal(2, tarea.Recordatorios.Count);
        exp.Activo = false;
        await db.SaveChangesAsync();
        req.Seguimiento.ClaveIdempotencia = Guid.NewGuid();
        Assert.True((await servicio.CrearParaExpedienteAsync(exp.ExpedienteId, req)).IsFailure);
    }

    [FactConBase]
    public async Task Calendario_Confirmacion_Y_Trazabilidad()
    {
        await aislada.VaciarAsync();
        await using var db = aislada.CrearContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        var (caso, _, req) = await Datos(db);
        var servicio = Servicio(db);
        var s = req.Seguimiento!;
        s.FechaExacta = null;
        s.FechaBase = new(2020, 12, 31);
        s.DiasHabiles = 0;
        Assert.True((await servicio.PrevisualizarAsync(caso.CasoId, null, req, default)).IsFailure);
        s.DiasHabiles = 2;
        DiaInhabil Dia(int dia, string texto) => new()
        {
            Fecha = new(2021, 1, dia), Descripcion = texto, FechaCreacion = DateTime.UtcNow
        };
        var inactivo = Dia(5, "inactivo");
        db.AddRange(Dia(1, "feriado"), Dia(4, "feria"), inactivo);
        await db.SaveChangesAsync();
        inactivo.Activo = false;
        await db.SaveChangesAsync();
        var vista = (await servicio.PrevisualizarAsync(caso.CasoId, null, req, default)).Value!;
        Assert.Equal(new DateOnly(2021, 1, 6), vista.FechaCalculada);
        Assert.Equal(new[] { 2020, 2021 }, vista.Advertencias.Select(x => x.Anio));
        s.FechaConfirmada = vista.FechaCalculada;
        db.Add(Dia(6, "feria"));
        await db.SaveChangesAsync();
        var cambio = await servicio.CrearParaCasoAsync(caso.CasoId, req);
        var actual = Assert.IsType<FechaSeguimientoCambiada>(Assert.Single(cambio.Errors)).VistaPrevia;
        Assert.Equal(new DateOnly(2021, 1, 7), actual.FechaCalculada);
        Assert.False(await db.Observaciones.AnyAsync(x => x.Texto == req.Texto));
        s.FechaConfirmada = actual.FechaCalculada;
        var alta = (await servicio.CrearParaCasoAsync(caso.CasoId, req)).Value!;
        db.Add(Dia(7, "feria"));
        await db.SaveChangesAsync();
        var repetido = (await servicio.CrearParaCasoAsync(caso.CasoId, req)).Value!;
        Assert.Equal(alta.ObservacionId, repetido.ObservacionId);
        Assert.Equal(new[] { 2020, 2021 }, repetido.Seguimiento!.Advertencias.Select(x => x.Anio));
        var entrada = await db.EntradasAgenda.AsNoTracking().Include(x => x.GeneracionRegla)
            .SingleAsync(x => x.ObservacionOrigenId == alta.ObservacionId);
        Assert.Null(entrada.GeneracionRegla);
        Assert.Equal(s.FechaBase, entrada.FechaBaseMovimiento);
        Assert.Equal(2, entrada.DiasHabilesMovimiento);
        Assert.Equal(s.FechaConfirmada, entrada.FechaVencimiento);
    }

    [FactConBase]
    public async Task Judicial_Habiles_Consulta_Posterior()
    {
        await using var db = aislada.CrearContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        var (_, exp, req) = await Datos(db);
        var servicio = Servicio(db);
        var datos = req.Seguimiento!;
        datos.FechaExacta = datos.FechaConfirmada = null;
        datos.FechaBase = new(2030, 1, 4); // Viernes
        datos.DiasHabiles = 1;
        datos.Aviso!.MinutosAnticipacion = 15;
        await db.DiasInhabiles.Where(x => x.Fecha == new DateOnly(2030, 1, 7))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Activo, false));
        var vista = await servicio.PrevisualizarAsync(null, exp.ExpedienteId, req, default);
        Assert.Equal(new DateOnly(2030, 1, 7), vista.Value!.FechaCalculada);
        datos.FechaConfirmada = vista.Value.FechaCalculada;
        var alta = (await servicio.CrearParaExpedienteAsync(exp.ExpedienteId, req)).Value!;
        db.ChangeTracker.Clear();
        var movimiento = await db.Observaciones.AsNoTracking().SingleAsync(x => x.ObservacionId == alta.ObservacionId);
        Assert.Equal(exp.ExpedienteId, movimiento.ExpedienteId);
        Assert.Equal(req.FechaMovimiento, movimiento.FechaMovimiento);
        var tarea = await db.EntradasAgenda.AsNoTracking().Include(x => x.Expedientes)
            .Include(x => x.Casos).Include(x => x.Recordatorios).Include(x => x.GeneracionRegla)
            .SingleAsync(x => x.EntradaAgendaId == alta.Seguimiento!.EntradaAgendaId);
        Assert.Equal(movimiento.ObservacionId, tarea.ObservacionOrigenId);
        Assert.Equal(exp.ExpedienteId, Assert.Single(tarea.Expedientes).ExpedienteId);
        Assert.Empty(tarea.Casos);
        Assert.Null(tarea.GeneracionRegla);
        Assert.Equal(datos.FechaBase, tarea.FechaBaseMovimiento);
        Assert.Equal(datos.DiasHabiles, tarea.DiasHabilesMovimiento);
        Assert.Equal(datos.FechaConfirmada, tarea.FechaVencimiento);
        Assert.Equal(EstadoEntradaAgenda.Pendiente, tarea.Estado);
        Assert.Equal(ClaseEntradaAgenda.Tarea, tarea.Clase);
        Assert.Single(tarea.Recordatorios, x => x.Origen == OrigenRecordatorioAgenda.Categoria);
        Assert.Single(tarea.Recordatorios, x => x.Origen == OrigenRecordatorioAgenda.Manual);
    }

    [FactConBase]
    public async Task Reintentos_Concurrentes_Y_Conflicto()
    {
        await using var db = aislada.CrearContexto();
        var (caso, _, req) = await Datos(db);
        async Task<long> Alta()
        {
            await using var otro = aislada.CrearContexto();
            return (await Servicio(otro).CrearParaCasoAsync(caso.CasoId, req)).Value!.ObservacionId;
        }
        var ids = await Task.WhenAll(Alta(), Alta(), Alta());
        Assert.Single(ids.Distinct());
        Assert.Single(await db.Observaciones.Where(x => x.Texto == req.Texto).ToListAsync());
        var tarea = Assert.Single(await db.EntradasAgenda.Include(x => x.Recordatorios)
            .Where(x => x.Titulo == req.Texto).ToListAsync());
        Assert.Equal(ids[0], tarea.ObservacionOrigenId);
        Assert.Single(tarea.Recordatorios);
        req.Texto += " distinto";
        var resultado = await Servicio(db).CrearParaCasoAsync(caso.CasoId, req);
        Assert.Equal("Seguimiento.ClaveReutilizada", Assert.Single(resultado.Errors).Code);
    }

    [FactConBase]
    public async Task Fallo_De_Aviso_Revierte_Todo()
    {
        await using var db = aislada.CrearContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        var (caso, _, req) = await Datos(db);
        var avisosAntes = await db.RecordatoriosAgenda.CountAsync();
        await db.Database.ExecuteSqlRawAsync(
            """ALTER TABLE "RecordatoriosAgenda" ADD CONSTRAINT fallo_qa CHECK (false) NOT VALID""");
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => Servicio(db).CrearParaCasoAsync(caso.CasoId, req));
        Assert.Contains("fallo_qa", error.InnerException!.Message);
        db.ChangeTracker.Clear();
        Assert.False(await db.Observaciones.AnyAsync(x => x.Texto == req.Texto));
        Assert.False(await db.EntradasAgenda.AnyAsync(x => x.Titulo == req.Texto));
        Assert.Equal(avisosAntes, await db.RecordatoriosAgenda.CountAsync());
    }
}
