using System.Data.Common;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Mantaras.Juridico.Application.Features.Panel.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.Cobro;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Mantaras.Juridico.Tests.Agenda;

// Estados simples de Agenda: completar directo y posponer (fecha + Pendiente en una operación).
// Cada operación usa su propio contexto, como cada solicitud de la API. Los datos llevan una
// marca única y se borran al terminar.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class PosponerAgendaTests : IAsyncLifetime
{
    private const string Posponedor = "posponedor";
    private static readonly TimeOnly Diez = new(10, 0);
    private static readonly TimeOnly Once = new(11, 30);

    private readonly BaseAislada _base;
    private readonly string _marca = "POSP " + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    private readonly List<long> _entradas = new();
    private long _categoriaId;

    public PosponerAgendaTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

    private static DateOnly Hoy => CriteriosAgenda.Hoy();

    public async Task InitializeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        // Categoría con un aviso predeterminado sobre el inicio: permite ver si se mueven o crean avisos.
        var categoria = new TipoEntradaAgenda
        {
            Nombre = $"{_marca} CATEGORIA", FechaCreacion = DateTime.UtcNow, UsuarioCreacion = "test", Activo = true,
        };
        categoria.RecordatoriosPredeterminados.Add(new RecordatorioPredeterminadoTipoAgenda
        {
            BaseCalculo = BaseCalculoRecordatorioAgenda.Inicio, MinutosAnticipacion = 60,
            FechaCreacion = DateTime.UtcNow, UsuarioCreacion = "test", Activo = true,
        });

        await using var db = _base.CrearContexto();
        db.Add(categoria);
        await db.SaveChangesAsync();
        _categoriaId = categoria.TipoEntradaAgendaId;
    }

    public async Task DisposeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await using var db = _base.CrearContexto();
        var expedientes = await db.Expedientes
            .Where(x => x.Caratula.StartsWith(_marca)).Select(x => x.ExpedienteId).ToArrayAsync();
        var entradas = _entradas
            .Concat(await db.AgendaGeneracionesReglas
                .Where(x => expedientes.Contains(x.ExpedienteOrigenId!.Value)
                    || x.ReglaVencimiento.Nombre.StartsWith(_marca))
                .Select(x => x.EntradaAgendaId).ToArrayAsync())
            .Concat(await db.EntradasAgenda
                .Where(x => x.TipoEntradaAgendaId == _categoriaId).Select(x => x.EntradaAgendaId).ToArrayAsync())
            .Distinct()
            .ToArray();

        await db.EnviosCobroExpedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.AgendaGeneracionesReglas.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.RecordatoriosAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgendaCasos.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgendaExpedientes.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.Set<RecordatorioPredeterminadoReglaVencimiento>()
            .Where(x => x.ReglaVencimiento.Nombre.StartsWith(_marca)).ExecuteDeleteAsync();
        await db.ReglasVencimiento.Where(x => x.Nombre.StartsWith(_marca)).ExecuteDeleteAsync();
        await db.Set<RecordatorioPredeterminadoTipoAgenda>()
            .Where(x => x.TipoEntradaAgendaId == _categoriaId).ExecuteDeleteAsync();
        await db.TiposEntradaAgenda.Where(x => x.Nombre.StartsWith(_marca)).ExecuteDeleteAsync();
        await db.CasosExpedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Expedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Casos.Where(x => x.Titulo.StartsWith(_marca)).ExecuteDeleteAsync();
    }

    // ---------- Completar ----------

    [FactConBase]
    public async Task Completar_directo_desde_cada_estado_abierto_incluidos_los_historicos()
    {
        foreach (var estado in CriteriosAgenda.EstadosAbiertos)
        {
            var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy, estado: estado);
            var detalle = await DetalleAsync(id);
            Assert.Contains(EstadoEntradaAgenda.Completada, detalle.TransicionesPermitidas);
            Assert.True(detalle.PuedePosponer);

            var result = await CambiarEstadoAsync(id, EstadoEntradaAgenda.Completada);

            Assert.True(result.IsSuccess, Errores(result));
            Assert.Equal(EstadoEntradaAgenda.Completada, result.Value!.Estado);
            Assert.False(result.Value.PuedePosponer);
            Assert.Equal(Posponedor, (await LeerAsync(id)).Entrada.UsuarioModificacion);
        }
    }

    // ---------- Posponer: fechas por tipo ----------

    [FactConBase]
    public async Task Tarea_desde_cada_estado_abierto_queda_pendiente_con_la_nueva_fecha_y_auditoria()
    {
        foreach (var estado in CriteriosAgenda.EstadosAbiertos)
        {
            var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy.AddDays(-2), horaInicio: Diez, estado: estado);
            var antes = await LeerAsync(id);
            Assert.Single(antes.Avisos);

            var result = await PosponerAsync(id, Hoy.AddDays(4));

            Assert.True(result.IsSuccess, Errores(result));
            var despues = await LeerAsync(id);
            Assert.Equal(EstadoEntradaAgenda.Pendiente, despues.Entrada.Estado);
            Assert.Equal(Hoy.AddDays(4), despues.Entrada.FechaInicio);
            Assert.Equal(Diez, despues.Entrada.HoraInicio);
            Assert.Null(despues.Entrada.FechaFin);
            Assert.Null(despues.Entrada.FechaVencimiento);
            Assert.Equal(Posponedor, despues.Entrada.UsuarioModificacion);
            Assert.True(despues.Entrada.FechaModificacion > (antes.Entrada.FechaModificacion ?? DateTime.MinValue));
            // El aviso no visto se mueve los mismos 6 días, con su hora y su origen.
            var aviso = Assert.Single(despues.Avisos);
            Assert.Equal(antes.Avisos[0].Id, aviso.Id);
            Assert.Equal(antes.Avisos[0].FechaProgramadaUtc.AddDays(6), aviso.FechaProgramadaUtc);
            Assert.Equal(OrigenRecordatorioAgenda.Categoria, aviso.Origen);
            Assert.Equal(Posponedor, aviso.UsuarioModificacion);
            // La respuesta es el detalle actualizado y ya no figura atrasada.
            Assert.Equal(EstadoEntradaAgenda.Pendiente, result.Value!.Estado);
            Assert.False(result.Value.EstaAtrasada);
            Assert.True(result.Value.PuedePosponer);
        }
    }

    [FactConBase]
    public async Task Evento_de_varios_dias_conserva_duracion_y_horas()
    {
        var id = await CrearAsync(
            ClaseEntradaAgenda.Cita, Hoy.AddDays(1), horaInicio: Diez, fechaFin: Hoy.AddDays(3), horaFin: Once
        );

        Assert.True((await PosponerAsync(id, Hoy.AddDays(10))).IsSuccess);

        var e = (await LeerAsync(id)).Entrada;
        Assert.Equal(
            (Hoy.AddDays(10), Diez, Hoy.AddDays(12), Once, (DateOnly?)null),
            (e.FechaInicio, e.HoraInicio, e.FechaFin, e.HoraFin, e.FechaVencimiento)
        );
    }

    [FactConBase]
    public async Task Vencimiento_mueve_la_fecha_limite_y_desplaza_inicio_y_fin()
    {
        var id = await CrearAsync(
            ClaseEntradaAgenda.Vencimiento, Hoy.AddDays(-3), vencimiento: Hoy.AddDays(-1), horaVencimiento: Once
        );
        Assert.True((await DetalleAsync(id)).EstaVencida);

        var result = await PosponerAsync(id, Hoy.AddDays(20));

        Assert.True(result.IsSuccess, Errores(result));
        var e = (await LeerAsync(id)).Entrada;
        Assert.Equal(
            (Hoy.AddDays(18), Hoy.AddDays(20), Once),
            (e.FechaInicio!.Value, e.FechaVencimiento!.Value, e.HoraVencimiento!.Value)
        );
        Assert.False(result.Value!.EstaVencida);
    }

    [FactConBase]
    public async Task Sin_clase_con_vencimiento_se_trata_como_vencimiento()
    {
        var id = await CrearAsync(null, Hoy, vencimiento: Hoy.AddDays(2));

        Assert.True((await PosponerAsync(id, Hoy.AddDays(9))).IsSuccess);

        var e = (await LeerAsync(id)).Entrada;
        Assert.Equal((Hoy.AddDays(7), Hoy.AddDays(9)), (e.FechaInicio!.Value, e.FechaVencimiento!.Value));
    }

    [FactConBase]
    public async Task Tarea_con_fecha_limite_no_la_mueve_y_rechaza_pasarla()
    {
        var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy, vencimiento: Hoy.AddDays(5));

        Assert.True((await PosponerAsync(id, Hoy.AddDays(5))).IsSuccess);
        var e = (await LeerAsync(id)).Entrada;
        Assert.Equal((Hoy.AddDays(5), Hoy.AddDays(5)), (e.FechaInicio!.Value, e.FechaVencimiento!.Value));

        await CambiarEstadoAsync(id, EstadoEntradaAgenda.EnCurso);
        var antes = await LeerAsync(id);
        var result = await PosponerAsync(id, Hoy.AddDays(6));

        Assert.Equal("Agenda.PosponerPosteriorAlVencimiento", Assert.Single(result.Errors).Code);
        VerificarSinCambios(antes, await LeerAsync(id));
    }

    [FactConBase]
    public async Task Tarea_sin_fecha_recibe_la_fecha_y_los_avisos_de_la_categoria()
    {
        var id = await CrearAsync(ClaseEntradaAgenda.Tarea, null);
        Assert.Empty((await LeerAsync(id)).Avisos);
        Assert.True((await DetalleAsync(id)).PuedePosponer);

        var result = await PosponerAsync(id, Hoy.AddDays(3));

        Assert.True(result.IsSuccess, Errores(result));
        var despues = await LeerAsync(id);
        Assert.Equal(
            (Hoy.AddDays(3), (TimeOnly?)null, (DateOnly?)null, (DateOnly?)null),
            (despues.Entrada.FechaInicio!.Value, despues.Entrada.HoraInicio, despues.Entrada.FechaFin, despues.Entrada.FechaVencimiento)
        );
        // Igual que al asignarle la primera fecha editando: 60 minutos antes de las 9:00 locales.
        var aviso = Assert.Single(despues.Avisos);
        Assert.True(aviso.Activo);
        var esperado = TimeZoneInfo.ConvertTimeToUtc(
            Hoy.AddDays(3).ToDateTime(new TimeOnly(8, 0)),
            TimeZoneInfo.FindSystemTimeZoneById(EntradaAgenda.ZonaHorariaPredeterminada)
        );
        Assert.Equal(esperado, aviso.FechaProgramadaUtc);
    }

    // ---------- Reglas y cobro ----------

    [FactConBase]
    public async Task Entrada_de_regla_no_se_pospone_y_queda_intacta()
    {
        var id = await AplicarReglaAsync();
        await CambiarEstadoAsync(id, EstadoEntradaAgenda.Pospuesta);
        var antes = await LeerAsync(id);
        var generacionAntes = await GeneracionAsync(id);
        Assert.False((await DetalleAsync(id)).PuedePosponer);

        var nueva = antes.Entrada.FechaVencimiento!.Value.AddDays(7);
        Assert.Equal("Agenda.PosponerGeneradaPorRegla", Assert.Single((await PosponerAsync(id, nueva)).Errors).Code);
        Assert.Equal("Agenda.PosponerGeneradaPorRegla", Assert.Single((await VistaPreviaAsync(id, nueva)).Errors).Code);

        VerificarSinCambios(antes, await LeerAsync(id));
        Assert.Equal(generacionAntes, await GeneracionAsync(id));
        // Sigue pudiendo completarse directo.
        Assert.True((await CambiarEstadoAsync(id, EstadoEntradaAgenda.Completada)).IsSuccess);
    }

    [FactConBase]
    public async Task Seguimiento_de_cobro_con_o_sin_vencimiento_no_se_pospone()
    {
        foreach (var conVencimiento in new[] { true, false })
        {
            var cobro = await CrearCobroAsync($"cobro {conVencimiento}");
            if (!conVencimiento)
            {
                await using var db = _base.CrearContexto();
                await db.EntradasAgenda.Where(x => x.EntradaAgendaId == cobro.EntradaId).ExecuteUpdateAsync(x => x
                    .SetProperty(e => e.FechaVencimiento, (DateOnly?)null)
                    .SetProperty(e => e.HoraVencimiento, (TimeOnly?)null));
            }

            var antes = await LeerAsync(cobro.EntradaId);
            var envioAntes = await EnvioAsync(cobro.ExpedienteId);
            var generacionAntes = await GeneracionAsync(cobro.EntradaId);
            var seguimientoAntes = await CobroAsync(cobro.ExpedienteId);
            var detalle = await DetalleAsync(cobro.EntradaId);
            Assert.False(detalle.PuedePosponer);
            Assert.Contains(EstadoEntradaAgenda.Completada, detalle.TransicionesPermitidas);

            var result = await PosponerAsync(cobro.EntradaId, Hoy.AddDays(15));

            Assert.Equal("Agenda.PosponerSeguimientoCobro", Assert.Single(result.Errors).Code);
            Assert.Equal(
                "Agenda.PosponerSeguimientoCobro",
                Assert.Single((await VistaPreviaAsync(cobro.EntradaId, Hoy.AddDays(15))).Errors).Code
            );
            VerificarSinCambios(antes, await LeerAsync(cobro.EntradaId));
            Assert.Equal(envioAntes, await EnvioAsync(cobro.ExpedienteId));
            Assert.Equal(generacionAntes, await GeneracionAsync(cobro.EntradaId));
            var seguimiento = await CobroAsync(cobro.ExpedienteId);
            Assert.Equal(
                (seguimientoAntes.FechaSeguimiento, seguimientoAntes.FechaVencimiento, seguimientoAntes.SeguimientoVencido),
                (seguimiento.FechaSeguimiento, seguimiento.FechaVencimiento, seguimiento.SeguimientoVencido)
            );
        }
    }

    [FactConBase]
    public async Task Seguimiento_anulado_o_retirado_no_se_puede_posponer_ni_reabrir()
    {
        foreach (var retirado in new[] { false, true })
        {
            await VerificarCerradoPorCobroAsync(retirado);
        }
    }

    private async Task VerificarCerradoPorCobroAsync(bool retirado)
    {
        var cobro = await CrearCobroAsync(retirado ? "retirado" : "anulado");
        var envioId = await EnvioIdAsync(cobro.ExpedienteId);
        if (retirado)
        {
            await new Cobros(_base, _marca).ConvertirEnHistoricoRetiradoAsync(envioId);
        }
        else
        {
            await using var db = _base.CrearContexto();
            Assert.True((await Cobros.Servicio(db, "editor").AnularEnvioAsync(envioId, new AnularEnvioCobroRequest())).IsSuccess);
        }

        var antes = await LeerAsync(cobro.EntradaId);
        var detalle = await DetalleAsync(cobro.EntradaId);
        Assert.False(detalle.PuedePosponer);
        Assert.Empty(detalle.TransicionesPermitidas);

        var result = await PosponerAsync(cobro.EntradaId, Hoy.AddDays(30));
        Assert.Equal("Agenda.SeguimientoRetiradoDeCobro", Assert.Single(result.Errors).Code);
        Assert.Equal(
            "Agenda.SeguimientoRetiradoDeCobro",
            Assert.Single((await VistaPreviaAsync(cobro.EntradaId, Hoy.AddDays(30))).Errors).Code
        );
        Assert.Equal(
            "Agenda.SeguimientoRetiradoDeCobro",
            Assert.Single((await CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente)).Errors).Code
        );
        VerificarSinCambios(antes, await LeerAsync(cobro.EntradaId));
    }

    // ---------- Rechazos y atomicidad ----------

    [FactConBase]
    public async Task Entradas_cerradas_no_se_posponen()
    {
        foreach (var estado in new[] { EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada })
        {
            var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy);
            await CambiarEstadoAsync(id, estado);
            var antes = await LeerAsync(id);
            Assert.False((await DetalleAsync(id)).PuedePosponer);

            var result = await PosponerAsync(id, Hoy.AddDays(1));

            Assert.Equal("Agenda.PosponerEntradaCerrada", Assert.Single(result.Errors).Code);
            VerificarSinCambios(antes, await LeerAsync(id));
        }
    }

    [FactConBase]
    public async Task Inexistente_y_fuera_de_rango_devuelven_error_sin_cambios()
    {
        Assert.Equal("Agenda.NoEncontrada", Assert.Single((await PosponerAsync(long.MaxValue, Hoy)).Errors).Code);

        var id = await CrearAsync(ClaseEntradaAgenda.Cita, Hoy, fechaFin: Hoy.AddDays(3));
        var antes = await LeerAsync(id);

        var result = await PosponerAsync(id, DateOnly.MaxValue.AddDays(-1));

        Assert.Equal("Agenda.PosponerFechaFueraDeRango", Assert.Single(result.Errors).Code);
        VerificarSinCambios(antes, await LeerAsync(id));
    }

    [FactConBase]
    public async Task Si_falla_la_confirmacion_no_cambia_ni_la_fecha_ni_el_estado_ni_los_avisos()
    {
        var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy, estado: EstadoEntradaAgenda.EnCurso);
        var antes = await LeerAsync(id);
        Assert.Single(antes.Avisos);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => PosponerAsync(id, Hoy.AddDays(2), new InterceptorConfirmacionFallida())
        );
        VerificarSinCambios(antes, await LeerAsync(id));

        // Después de la falla se puede posponer con normalidad.
        Assert.True((await PosponerAsync(id, Hoy.AddDays(2))).IsSuccess);
        Assert.Equal(EstadoEntradaAgenda.Pendiente, (await LeerAsync(id)).Entrada.Estado);
    }

    [FactConBase]
    public async Task Repetir_con_la_misma_fecha_se_rechaza_sin_cambios()
    {
        var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy);
        Assert.True((await PosponerAsync(id, Hoy.AddDays(1))).IsSuccess);
        var antes = await LeerAsync(id);

        var result = await PosponerAsync(id, Hoy.AddDays(1), usuario: "otro");

        Assert.Equal("Agenda.PosponerFechaNoPosterior", Assert.Single(result.Errors).Code);
        VerificarSinCambios(antes, await LeerAsync(id));
    }

    // ---------- Fecha válida ----------

    [FactConBase]
    public async Task La_fecha_no_puede_ser_anterior_a_hoy_y_tiene_que_ser_posterior_a_la_que_cambia()
    {
        // Atrasada: hoy es válido aunque la entrada sea de antes.
        var atrasada = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy.AddDays(-5));
        var antes = await LeerAsync(atrasada);
        Assert.Equal("Agenda.PosponerFechaPasada", Assert.Single((await PosponerAsync(atrasada, Hoy.AddDays(-1))).Errors).Code);
        VerificarSinCambios(antes, await LeerAsync(atrasada));
        Assert.True((await PosponerAsync(atrasada, Hoy)).IsSuccess);

        // Futura: tiene que ser posterior a su fecha, no alcanza con no ser pasada.
        var futura = await CrearAsync(ClaseEntradaAgenda.Cita, Hoy.AddDays(5));
        antes = await LeerAsync(futura);
        foreach (var fecha in new[] { Hoy.AddDays(3), Hoy.AddDays(5) })
        {
            Assert.Equal("Agenda.PosponerFechaNoPosterior", Assert.Single((await PosponerAsync(futura, fecha)).Errors).Code);
            Assert.Equal("Agenda.PosponerFechaNoPosterior", Assert.Single((await VistaPreviaAsync(futura, fecha)).Errors).Code);
        }
        VerificarSinCambios(antes, await LeerAsync(futura));

        // En un vencimiento se compara con la fecha límite, no con el inicio.
        var vencimiento = await CrearAsync(ClaseEntradaAgenda.Vencimiento, Hoy, vencimiento: Hoy.AddDays(4));
        Assert.Equal("Agenda.PosponerFechaNoPosterior", Assert.Single((await PosponerAsync(vencimiento, Hoy.AddDays(2))).Errors).Code);
        Assert.True((await PosponerAsync(vencimiento, Hoy.AddDays(5))).IsSuccess);

        // Sin fecha: solo se exige que no sea anterior a hoy.
        var sinFecha = await CrearAsync(ClaseEntradaAgenda.Tarea, null);
        Assert.Equal("Agenda.PosponerFechaPasada", Assert.Single((await PosponerAsync(sinFecha, Hoy.AddDays(-1))).Errors).Code);
        Assert.True((await PosponerAsync(sinFecha, Hoy)).IsSuccess);
    }

    // ---------- Avisos ----------

    [FactConBase]
    public async Task Mueve_los_avisos_no_vistos_con_hora_y_origen_y_no_toca_vistos_ni_dados_de_baja()
    {
        // Inicio hace 10 días a las 10:00. Avisos: categoría 60 min antes (no visto), manual
        // 3 días antes (no visto), manual 1 día antes (visto) y manual 2 días antes (dado de baja).
        var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy.AddDays(-10), horaInicio: Diez);
        var manual = await CrearAvisoAsync(id, BaseCalculoRecordatorioAgenda.Inicio, 4320);
        var visto = await CrearAvisoAsync(id, BaseCalculoRecordatorioAgenda.Inicio, 1440);
        var baja = await CrearAvisoAsync(id, BaseCalculoRecordatorioAgenda.Inicio, 2880);
        await AtenderAvisoAsync(visto);
        await QuitarAvisoAsync(baja);
        var antes = await LeerAsync(id);
        Assert.Equal(4, antes.Avisos.Length);

        // 11 días después: el de categoría queda mañana (futuro) y el manual, hace 2 días (pasado).
        var vista = await VistaPreviaAsync(id, Hoy.AddDays(1));
        Assert.True(vista.IsSuccess, Errores(vista));
        Assert.Equal(
            (CampoPospuestoAgenda.FechaInicio, (DateOnly?)Hoy.AddDays(1), 2, 0, 1, 1),
            (vista.Value!.Campo, vista.Value.FechaInicio, vista.Value.AvisosAMover, vista.Value.AvisosACrear,
                vista.Value.AvisosEnElPasado, vista.Value.AvisosVistosSinCambios)
        );
        // La vista previa no guarda nada.
        VerificarSinCambios(antes, await LeerAsync(id));

        Assert.True((await PosponerAsync(id, Hoy.AddDays(1))).IsSuccess);

        var despues = await LeerAsync(id);
        Assert.Equal(antes.Avisos.Select(x => x.Id), despues.Avisos.Select(x => x.Id));
        foreach (var (a, d) in antes.Avisos.Zip(despues.Avisos))
        {
            Assert.Equal((a.Activo, a.Atendido, a.Origen), (d.Activo, d.Atendido, d.Origen));
            var seMueve = a.Activo && !a.Atendido;
            Assert.Equal(seMueve ? a.FechaProgramadaUtc.AddDays(11) : a.FechaProgramadaUtc, d.FechaProgramadaUtc);
            Assert.Equal(seMueve ? Posponedor : a.UsuarioModificacion, d.UsuarioModificacion);
        }
        Assert.Contains(despues.Avisos, x => x.Id == manual && x.Origen == OrigenRecordatorioAgenda.Manual);
        // Hora local conservada: sigue a las 9:00 de Argentina.
        var zona = TimeZoneInfo.FindSystemTimeZoneById(EntradaAgenda.ZonaHorariaPredeterminada);
        var categoria = despues.Avisos.Single(x => x.Origen == OrigenRecordatorioAgenda.Categoria);
        Assert.Equal(
            Hoy.AddDays(1).ToDateTime(new TimeOnly(9, 0)),
            TimeZoneInfo.ConvertTimeFromUtc(categoria.FechaProgramadaUtc, zona)
        );
    }

    [FactConBase]
    public async Task Si_un_aviso_movido_coincide_con_uno_visto_se_rechaza_sin_cambios()
    {
        // Tarea mañana a las 10:00 (aviso de categoría mañana 9:00) con fecha límite en 5 días a
        // las 10:00 y un aviso manual visto pasado mañana a las 9:00 (3 días y 1 hora antes).
        var id = await CrearAsync(
            ClaseEntradaAgenda.Tarea, Hoy.AddDays(1), horaInicio: Diez, vencimiento: Hoy.AddDays(5), horaVencimiento: Diez
        );
        await AtenderAvisoAsync(await CrearAvisoAsync(id, BaseCalculoRecordatorioAgenda.Vencimiento, 4380));
        var antes = await LeerAsync(id);

        Assert.Equal("Agenda.RecordatorioDuplicado", Assert.Single((await VistaPreviaAsync(id, Hoy.AddDays(2))).Errors).Code);
        Assert.Equal("Agenda.RecordatorioDuplicado", Assert.Single((await PosponerAsync(id, Hoy.AddDays(2))).Errors).Code);
        VerificarSinCambios(antes, await LeerAsync(id));

        // Con otra fecha no choca.
        Assert.True((await PosponerAsync(id, Hoy.AddDays(3))).IsSuccess);
    }

    [FactConBase]
    public async Task Vista_previa_de_una_entrada_sin_fecha_informa_los_avisos_a_crear()
    {
        var id = await CrearAsync(ClaseEntradaAgenda.Tarea, null);
        var antes = await LeerAsync(id);

        var vista = await VistaPreviaAsync(id, Hoy.AddDays(2));

        Assert.True(vista.IsSuccess, Errores(vista));
        Assert.Equal(
            (CampoPospuestoAgenda.SinFecha, (DateOnly?)Hoy.AddDays(2), 0, 1, 0, 0),
            (vista.Value!.Campo, vista.Value.FechaInicio, vista.Value.AvisosAMover, vista.Value.AvisosACrear,
                vista.Value.AvisosEnElPasado, vista.Value.AvisosVistosSinCambios)
        );
        VerificarSinCambios(antes, await LeerAsync(id));
    }

    [FactConBase]
    public async Task Editar_sigue_sin_mover_los_avisos()
    {
        var id = await CrearAsync(ClaseEntradaAgenda.Tarea, Hoy.AddDays(1), horaInicio: Diez);
        var antes = await LeerAsync(id);

        await using (var db = _base.CrearContexto())
        {
            var result = await Agenda(db, Posponedor).ActualizarAsync(id, new GuardarEntradaAgendaRequest
            {
                TipoEntradaAgendaId = _categoriaId, Titulo = $"{_marca} editada", Clase = ClaseEntradaAgenda.Tarea,
                FechaInicio = Hoy.AddDays(8), HoraInicio = Diez,
            });
            Assert.True(result.IsSuccess, Errores(result));
        }

        Assert.Equal(antes.Avisos, (await LeerAsync(id)).Avisos);
    }

    // ---------- Regresión: listado, filtros y panel ----------

    [FactConBase]
    public async Task Listado_filtros_y_panel_reflejan_la_entrada_pospuesta()
    {
        var id = await CrearAsync(ClaseEntradaAgenda.Vencimiento, Hoy.AddDays(-2), vencimiento: Hoy.AddDays(-2));
        var item = Assert.Single(await ListarAsync(new BuscarAgendaRequest { SoloAbiertas = true }));
        Assert.True(item.EstaVencida);
        Assert.True(item.PuedePosponer);
        var panelAntes = await PanelAsync();

        Assert.True((await PosponerAsync(id, Hoy.AddDays(30))).IsSuccess);

        item = Assert.Single(await ListarAsync(new BuscarAgendaRequest { SoloAbiertas = true }));
        Assert.False(item.EstaVencida);
        Assert.Empty(await ListarAsync(new BuscarAgendaRequest { Hasta = Hoy }));
        var panelDespues = await PanelAsync();
        Assert.Equal(panelAntes.Vencidos - 1, panelDespues.Vencidos);
        // El panel cuenta como próximo todo lo que vence después de hoy.
        Assert.Equal(panelAntes.Proximos + 1, panelDespues.Proximos);
        Assert.Equal((panelAntes.Hoy, panelAntes.Atrasados), (panelDespues.Hoy, panelDespues.Atrasados));
    }

    // ---------- Ayudas ----------

    private async Task<long> CrearAsync(
        ClaseEntradaAgenda? clase,
        DateOnly? inicio,
        TimeOnly? horaInicio = null,
        DateOnly? fechaFin = null,
        TimeOnly? horaFin = null,
        DateOnly? vencimiento = null,
        TimeOnly? horaVencimiento = null,
        EstadoEntradaAgenda estado = EstadoEntradaAgenda.Pendiente
    )
    {
        await using var db = _base.CrearContexto();
        var result = await Agenda(db, "creador").CrearAsync(new GuardarEntradaAgendaRequest
        {
            TipoEntradaAgendaId = _categoriaId, Titulo = $"{_marca} {clase}", Clase = clase,
            FechaInicio = inicio, HoraInicio = horaInicio, FechaFin = fechaFin, HoraFin = horaFin,
            FechaVencimiento = vencimiento, HoraVencimiento = horaVencimiento,
        });
        Assert.True(result.IsSuccess, Errores(result));
        var id = result.Value!.EntradaAgendaId;
        _entradas.Add(id);

        // Estados históricos (EnCurso, Pospuesta): se dejan como los guardó una versión anterior.
        if (estado != EstadoEntradaAgenda.Pendiente)
        {
            await db.EntradasAgenda.Where(x => x.EntradaAgendaId == id)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Estado, estado));
        }

        return id;
    }

    private async Task<long> AplicarReglaAsync()
    {
        long reglaId;
        await using (var db = _base.CrearContexto())
        {
            var regla = new ReglaVencimiento
            {
                TipoEntradaAgendaId = _categoriaId, Nombre = $"{_marca} REGLA", CantidadDias = 10,
                TipoComputo = TipoComputoPlazo.DiasCorridos, HoraSugerida = Diez,
                FechaCreacion = DateTime.UtcNow, UsuarioCreacion = "test", Activo = true,
            };
            db.Add(regla);
            await db.SaveChangesAsync();
            reglaId = regla.ReglaVencimientoId;
        }

        await using var contexto = _base.CrearContexto();
        var result = await new ReglasVencimientoService(new AgendaRepository(contexto), new UsuarioFalso("test"))
            .AplicarAsync(reglaId, new AplicarReglaVencimientoRequest
            {
                FechaBase = Hoy, OrigenFechaBase = OrigenFechaBaseAgenda.Manual, ClaveIdempotencia = _marca,
            });
        Assert.True(result.IsSuccess, Errores(result));
        return result.Value!.Entrada.EntradaAgendaId;
    }

    private async Task<(long ExpedienteId, long EntradaId)> CrearCobroAsync(string nombre)
    {
        var ahora = DateTime.UtcNow;
        var caratula = $"{_marca} {nombre}";
        await using var lectura = _base.CrearContexto();
        var caso = new Caso
        {
            Titulo = caratula, FaseInterna = "PRUEBA", FechaCreacion = ahora, Activo = true,
            TipoExpedienteAdministrativoId = await lectura.TiposExpedienteAdministrativo
                .Where(x => x.Codigo == TipoExpedienteAdministrativo.CodigoSentenciaJudicial)
                .Select(x => x.TipoExpedienteAdministrativoId)
                .SingleAsync(),
        };
        var expediente = new Expediente
        {
            Caratula = caratula, TipoExpediente = TipoExpediente.Principal, Activo = true,
            FechaCreacion = ahora, UsuarioCreacion = "test",
        };
        expediente.Casos.Add(new CasoExpediente { Caso = caso, Expediente = expediente });

        await using (var db = _base.CrearContexto())
        {
            db.Add(expediente);
            await db.SaveChangesAsync();
        }

        await using var contexto = _base.CrearContexto();
        // Envío de hace un año: los 120 días hábiles ya pasaron y el seguimiento figura vencido.
        var result = await Cobros.Servicio(contexto, "editor").RegistrarEnvioAsync(caso.CasoId, new RegistrarEnvioCobroAdministrativoRequest
        {
            ExpedienteId = expediente.ExpedienteId, TipoDocumento = TipoDocumentoCobro.Cedula, FechaEnvio = Hoy.AddYears(-1),
            PlazoCantidad = 120, TipoDias = TipoDiasPlazoCobro.Judiciales, ClaveSolicitud = caratula,
        });
        Assert.True(result.IsSuccess, Errores(result));
        return (expediente.ExpedienteId, result.Value.Envio.EntradaAgendaId);
    }

    private async Task<Result<EntradaAgendaResponse>> PosponerAsync(
        long id,
        DateOnly fecha,
        IInterceptor? interceptor = null,
        string usuario = Posponedor
    )
    {
        await using var db = CrearContexto(interceptor);
        return await Agenda(db, usuario).PosponerAsync(id, new PosponerEntradaAgendaRequest { Fecha = fecha });
    }

    private async Task<Result<PosponerVistaPreviaResponse>> VistaPreviaAsync(long id, DateOnly fecha)
    {
        await using var db = _base.CrearContexto();
        return await Agenda(db, "consulta").VistaPreviaPosponerAsync(id, new PosponerEntradaAgendaRequest { Fecha = fecha });
    }

    private RecordatoriosAgendaService Avisos(JuridicoDbContext db) => new(
        new AgendaRepository(db), new RecordatoriosAgendaRepository(db), new UsuarioFalso("avisos")
    );

    private async Task<long> CrearAvisoAsync(long entradaId, BaseCalculoRecordatorioAgenda baseCalculo, int minutos)
    {
        await using var db = _base.CrearContexto();
        var result = await Avisos(db).CrearAsync(entradaId, new CrearRecordatorioAgendaRequest
        {
            BaseCalculo = baseCalculo, MinutosAnticipacion = minutos,
        });
        Assert.True(result.IsSuccess, Errores(result));
        return result.Value!.RecordatorioAgendaId;
    }

    private async Task AtenderAvisoAsync(long avisoId)
    {
        await using var db = _base.CrearContexto();
        Assert.True((await Avisos(db).AtenderAsync(avisoId)).IsSuccess);
    }

    private async Task QuitarAvisoAsync(long avisoId)
    {
        await using var db = _base.CrearContexto();
        Assert.True((await Avisos(db).QuitarAsync(avisoId)).IsSuccess);
    }

    private async Task<Result<EntradaAgendaResponse>> CambiarEstadoAsync(long id, EstadoEntradaAgenda estado)
    {
        await using var db = _base.CrearContexto();
        return await Agenda(db, Posponedor).CambiarEstadoAsync(id, new CambiarEstadoAgendaRequest { Estado = estado });
    }

    private async Task<EntradaAgendaResponse> DetalleAsync(long id)
    {
        await using var db = _base.CrearContexto();
        return (await Agenda(db, "consulta").ObtenerPorIdAsync(id)).Value!;
    }

    private async Task<IReadOnlyCollection<EntradaAgendaListadoResponse>> ListarAsync(BuscarAgendaRequest filtro)
    {
        filtro.TipoEntradaAgendaId = _categoriaId;
        filtro.PageSize = 100;
        await using var db = _base.CrearContexto();
        var pagina = await Agenda(db, "consulta").BuscarAsync(filtro);
        Assert.Equal(pagina.Items.Count, pagina.TotalItems);
        return pagina.Items;
    }

    private async Task<Application.Features.Panel.Responses.PanelAgendaResponse> PanelAsync()
    {
        await using var db = _base.CrearContexto();
        return (await new PanelService(new PanelRepository(db)).ObtenerResumenAsync()).Agenda;
    }

    private async Task<Application.Features.Expedientes.Responses.EnvioCobroResponse> CobroAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        return (await Expedientes(db).ObtenerPorIdAsync(expedienteId)).Value!.EnvioCobro!;
    }

    private async Task<long> EnvioIdAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        return await db.EnviosCobroExpedientes.Where(e => e.ExpedienteId == expedienteId)
            .Select(e => e.EnvioCobroExpedienteId).SingleAsync();
    }

    private async Task<object> EnvioAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        var x = await db.EnviosCobroExpedientes.AsNoTracking().SingleAsync(e => e.ExpedienteId == expedienteId);
        return (x.EnvioCobroExpedienteId, x.FechaEnvio, x.TipoDocumento, x.FechaRetiro, x.FechaModificacion, x.AgendaGeneracionReglaId);
    }

    private async Task<object> GeneracionAsync(long entradaId)
    {
        await using var db = _base.CrearContexto();
        var x = await db.AgendaGeneracionesReglas.AsNoTracking().SingleAsync(g => g.EntradaAgendaId == entradaId);
        return (x.AgendaGeneracionReglaId, x.FechaBase, x.ReglaVencimientoId, x.FechaModificacion, string.Join(",", x.AniosSinCalendario));
    }

    private async Task<Estado> LeerAsync(long id)
    {
        await using var db = _base.CrearContexto();
        var avisos = await db.RecordatoriosAgenda.AsNoTracking()
            .Where(x => x.EntradaAgendaId == id)
            .OrderBy(x => x.RecordatorioAgendaId)
            .ToListAsync();
        return new Estado(
            await db.EntradasAgenda.AsNoTracking().SingleAsync(x => x.EntradaAgendaId == id),
            avisos.Select(x => new Aviso(
                x.RecordatorioAgendaId, x.Activo, x.Atendido, x.FechaProgramadaUtc, x.Origen,
                x.FechaModificacion, x.UsuarioModificacion
            )).ToArray()
        );
    }

    private static void VerificarSinCambios(Estado antes, Estado despues)
    {
        Assert.Equal(Foto(antes.Entrada), Foto(despues.Entrada));
        Assert.Equal(antes.Avisos, despues.Avisos);
    }

    private static object Foto(EntradaAgenda x) => (
        (x.Estado, x.FechaInicio, x.HoraInicio, x.FechaFin, x.HoraFin),
        (x.FechaVencimiento, x.HoraVencimiento, x.FechaModificacion, x.UsuarioModificacion)
    );

    private static string Errores<T>(Result<T> result) => string.Join(", ", result.Errors.Select(x => x.Code));

    private static AgendaService Agenda(JuridicoDbContext db, string usuario) =>
        new(new AgendaRepository(db), new UsuarioFalso(usuario), new AgendaOptions());

    private static ExpedientesService Expedientes(JuridicoDbContext db)
    {
        var usuario = new UsuarioFalso("editor");
        return new ExpedientesService(
            new ExpedienteRepository(db), new CasoRepository(db), new JuzgadoRepository(db),
            new ReglasVencimientoService(new AgendaRepository(db), usuario), usuario
        );
    }

    private static JuridicoDbContext CrearContexto(IInterceptor? interceptor)
    {
        var opciones = new DbContextOptionsBuilder<JuridicoDbContext>().UseNpgsql(BaseAislada.CadenaConexion!);
        if (interceptor is not null)
        {
            opciones.AddInterceptors(interceptor);
        }

        return new JuridicoDbContext(opciones.Options);
    }

    private sealed record Estado(EntradaAgenda Entrada, Aviso[] Avisos);

    private sealed record Aviso(
        long Id,
        bool Activo,
        bool Atendido,
        DateTime FechaProgramadaUtc,
        OrigenRecordatorioAgenda Origen,
        DateTime? FechaModificacion,
        string? UsuarioModificacion
    );

    // Con la fecha y el estado ya escritos, falla la confirmación.
    private sealed class InterceptorConfirmacionFallida : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("Falla simulada al confirmar.");
    }

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public UsuarioFalso(string usuario)
        {
            Usuario = usuario;
        }

        public long? UsuarioId => null;

        public string Usuario { get; }
    }
}
