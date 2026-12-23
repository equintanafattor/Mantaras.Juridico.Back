using System.Data.Common;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Expedientes;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Mantaras.Juridico.Application.Features.Panel.Responses;
using Mantaras.Juridico.Application.Features.Panel.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

// Copia sin cambios de la prueba anterior (HEAD), contra el backend nuevo: contrato anterior de cobro.
namespace Mantaras.Juridico.Tests.ContratoAnterior;

// Retiro del seguimiento de cobro con los servicios, las transacciones y los bloqueos reales.
// Cada operación usa su propio contexto, como cada solicitud de la API. Los datos llevan
// una marca única y se borran al terminar.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class QuitarDeCobroContratoAnteriorTests : IAsyncLifetime
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(20);

    private readonly BaseAislada _base;
    private readonly string _marca = "RETIRO " + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    public QuitarDeCobroContratoAnteriorTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

    private static DateOnly Hoy => CriteriosAgenda.Hoy();

    // Con esta fecha, los 120 días hábiles ya pasaron: seguimiento y aviso vencidos.
    private static DateOnly EnvioAntiguo => Hoy.AddYears(-1);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await using var db = _base.CrearContexto();
        var expedientes = await db.Expedientes
            .Where(x => x.Caratula.StartsWith(_marca)).Select(x => x.ExpedienteId).ToArrayAsync();
        var entradas = await db.AgendaGeneracionesReglas
            .Where(x => expedientes.Contains(x.ExpedienteOrigenId!.Value)).Select(x => x.EntradaAgendaId).ToArrayAsync();

        await db.EnviosCobroExpedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.AgendaGeneracionesReglas.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.RecordatoriosAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgendaCasos.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgendaExpedientes.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.CasosExpedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Expedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Casos.Where(x => x.Titulo.StartsWith(_marca)).ExecuteDeleteAsync();
    }

    [FactConBase]
    public async Task Seguimiento_abierto_se_cancela_y_conserva_todo_lo_demas()
    {
        foreach (var estado in CriteriosAgenda.EstadosAbiertos)
        {
            var cobro = await CrearAsync($"abierto {estado}");
            if (estado != EstadoEntradaAgenda.Pendiente)
            {
                Assert.True((await CambiarEstadoAsync(cobro.EntradaId, estado)).IsSuccess);
            }

            var antes = await LeerAsync(cobro);
            var respuesta = (await QuitarAsync(cobro, "ana")).Value!;
            var despues = await LeerAsync(cobro);

            Assert.True(respuesta.Retirado);
            Assert.Equal("ana", respuesta.UsuarioRetiro);
            Assert.Equal(EstadoEntradaAgenda.Cancelada, respuesta.EstadoSeguimiento);
            Assert.False(respuesta.SeguimientoVencido);

            // La fecha de la respuesta es la guardada, sin diferencias de precisión.
            Assert.Equal(respuesta.FechaRetiro, despues.Envio.FechaRetiro);
            Assert.InRange(DateTime.UtcNow - respuesta.FechaRetiro!.Value, TimeSpan.Zero, TimeSpan.FromMinutes(1));
            Assert.Equal("ana", despues.Envio.UsuarioRetiro);

            // La cancelación queda con la misma auditoría que el retiro.
            Assert.Equal(
                (EstadoEntradaAgenda.Cancelada, (DateTime?)respuesta.FechaRetiro, "ana"),
                (despues.Entrada.Estado, despues.Entrada.FechaModificacion, despues.Entrada.UsuarioModificacion)
            );

            // Se conservan el envío, el judicial, la generación, las fechas y los avisos.
            Assert.True(despues.Envio.Activo);
            Assert.Equal(
                (antes.Envio.TipoDocumento, antes.Envio.FechaEnvio, antes.Envio.FechaCreacion, antes.Envio.UsuarioCreacion),
                (despues.Envio.TipoDocumento, despues.Envio.FechaEnvio, despues.Envio.FechaCreacion, despues.Envio.UsuarioCreacion)
            );
            Assert.Equal(antes.Envio.AgendaGeneracionReglaId, despues.Envio.AgendaGeneracionReglaId);
            Assert.Equal(antes.Entrada.FechaVencimiento, despues.Entrada.FechaVencimiento);
            Assert.Equal(antes.Expediente, despues.Expediente);
            Assert.NotEmpty(antes.Avisos);
            Assert.Equal(antes.Avisos, despues.Avisos);
            Assert.Equal((1, 1), (despues.Envios, despues.Generaciones));
        }
    }

    [FactConBase]
    public async Task Seguimiento_cerrado_conserva_su_estado_y_su_auditoria()
    {
        foreach (var estado in new[] { EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada })
        {
            var cobro = await CrearAsync($"cerrado {estado}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, estado)).IsSuccess);
            var antes = await LeerAsync(cobro);

            var respuesta = (await QuitarAsync(cobro, "ana")).Value!;
            var despues = await LeerAsync(cobro);

            Assert.True(respuesta.Retirado);
            Assert.Equal(estado, respuesta.EstadoSeguimiento);
            Assert.Equal("agenda", despues.Entrada.UsuarioModificacion);
            Assert.Equal(
                (antes.Entrada.Estado, antes.Entrada.FechaModificacion),
                (despues.Entrada.Estado, despues.Entrada.FechaModificacion)
            );
            Assert.Equal("ana", despues.Envio.UsuarioRetiro);
        }
    }

    [FactConBase]
    public async Task Repetir_no_cambia_nada()
    {
        var cobro = await CrearAsync("repetido");
        var primera = (await QuitarAsync(cobro, "ana")).Value!;
        var antes = await LeerAsync(cobro);

        var segunda = (await QuitarAsync(cobro, "beto")).Value!;

        Assert.Equal((primera.FechaRetiro, "ana"), (segunda.FechaRetiro, segunda.UsuarioRetiro));
        VerificarSinCambios(antes, await LeerAsync(cobro));
    }

    [FactConBase]
    public async Task No_se_puede_reabrir_el_seguimiento_retirado_y_el_historial_se_puede_consultar()
    {
        // Retirado con la entrada abierta (la cancela), completada y cancelada.
        foreach (var previo in new[]
        {
            EstadoEntradaAgenda.Pendiente, EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada,
        })
        {
            var cobro = await CrearAsync($"reabrir {previo}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, previo)).IsSuccess);

            Assert.True((await QuitarAsync(cobro, "ana")).IsSuccess);
            var antes = await LeerAsync(cobro);

            foreach (var estado in CriteriosAgenda.EstadosAbiertos)
            {
                var error = Assert.Single((await CambiarEstadoAsync(cobro.EntradaId, estado)).Errors);
                Assert.Equal(AgendaErrors.SeguimientoRetiradoDeCobro, error);
                VerificarSinCambios(antes, await LeerAsync(cobro));
            }

            // Repetir el estado actual sigue siendo válido y no cambia nada.
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, antes.Entrada.Estado)).IsSuccess);
            VerificarSinCambios(antes, await LeerAsync(cobro));

            // El historial se consulta igual, sin ofrecer la reapertura.
            await using var db = _base.CrearContexto();
            var detalle = (await Agenda(db).ObtenerPorIdAsync(cobro.EntradaId)).Value!;
            Assert.Equal(antes.Entrada.Estado, detalle.Estado);
            Assert.Empty(detalle.TransicionesPermitidas);
            var item = Assert.Single((await Agenda(db).BuscarAsync(
                new BuscarAgendaRequest { ExpedienteId = cobro.ExpedienteId }
            )).Items);
            Assert.Equal(antes.Entrada.Estado, item.Estado);
            Assert.Empty(item.TransicionesPermitidas);
            Assert.Equal(1, await ContarAvisosAsync(cobro, null, soloAbiertas: false));
            Assert.True((await DetalleAsync(cobro)).EnvioCobro!.Retirado);
        }
    }

    [FactConBase]
    public async Task Un_seguimiento_cerrado_sin_retirar_se_puede_reabrir()
    {
        var retirado = await CrearAsync("retirado");
        Assert.True((await QuitarAsync(retirado, "ana")).IsSuccess);

        foreach (var estado in new[] { EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada })
        {
            var cobro = await CrearAsync($"sin retirar {estado}");
            var cerrada = (await CambiarEstadoAsync(cobro.EntradaId, estado)).Value!;
            Assert.Equal(new[] { EstadoEntradaAgenda.Pendiente }, cerrada.TransicionesPermitidas);

            var reabierta = (await CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente)).Value!;
            Assert.Equal(EstadoEntradaAgenda.Pendiente, reabierta.Estado);
            Assert.Equal(4, reabierta.TransicionesPermitidas.Count);
        }
    }

    [FactConBase]
    public async Task Si_se_esta_retirando_la_reapertura_espera_y_se_rechaza()
    {
        // Abierta: el retiro la cancela, y pasar a Pendiente sería una reapertura.
        // Cerrada: el retiro no cambia la entrada, pero igual tiene que bloquearla.
        foreach (var previo in new[]
        {
            EstadoEntradaAgenda.EnCurso, EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada,
        })
        {
            var cobro = await CrearAsync($"retiro y reapertura {previo}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, previo)).IsSuccess);
            var pausa = new InterceptorConfirmacion();

            var quitar = Task.Run(() => QuitarAsync(cobro, "ana", pausa));
            await pausa.Alcanzada.WaitAsync(Espera);
            var reabrir = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente));
            await EsperarBloqueoAsync();
            Assert.False(reabrir.IsCompleted);
            pausa.Continuar();

            Assert.True((await quitar.WaitAsync(Espera)).IsSuccess);
            Assert.Equal(
                AgendaErrors.SeguimientoRetiradoDeCobro,
                Assert.Single((await reabrir.WaitAsync(Espera)).Errors)
            );
            var final = await LeerAsync(cobro);
            Assert.Equal("ana", final.Envio.UsuarioRetiro);
            Assert.Equal(
                previo == EstadoEntradaAgenda.EnCurso ? EstadoEntradaAgenda.Cancelada : previo,
                final.Entrada.Estado
            );
        }
    }

    [FactConBase]
    public async Task Si_se_esta_reabriendo_el_retiro_espera_y_la_cancela()
    {
        foreach (var previo in new[] { EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada })
        {
            var cobro = await CrearAsync($"reapertura y retiro {previo}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, previo)).IsSuccess);
            var pausa = new InterceptorConfirmacion();

            var reabrir = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente, pausa));
            await pausa.Alcanzada.WaitAsync(Espera);
            var quitar = Task.Run(() => QuitarAsync(cobro, "ana"));
            await EsperarBloqueoAsync();
            Assert.False(quitar.IsCompleted);
            pausa.Continuar();

            Assert.True((await reabrir.WaitAsync(Espera)).IsSuccess);
            Assert.Equal(EstadoEntradaAgenda.Cancelada, (await quitar.WaitAsync(Espera)).Value!.EstadoSeguimiento);
            var final = await LeerAsync(cobro);
            Assert.Equal(
                (EstadoEntradaAgenda.Cancelada, "ana"),
                (final.Entrada.Estado, final.Entrada.UsuarioModificacion)
            );
        }
    }

    [FactConBase]
    public async Task Carreras_entre_retiro_y_reapertura_nunca_dejan_abierto_un_retirado()
    {
        for (var vuelta = 0; vuelta < 30; vuelta++)
        {
            var previo = vuelta % 2 == 0 ? EstadoEntradaAgenda.Completada : EstadoEntradaAgenda.Cancelada;
            var cobro = await CrearAsync($"carrera {vuelta}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, previo)).IsSuccess);
            var largada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<T> Largar<T>(int demora, Func<Task<T>> operacion)
            {
                await largada.Task;
                await Task.Delay(demora);
                return await operacion();
            }

            // Alterna cuál sale primero.
            var retiros = Enumerable.Range(0, 2)
                .Select(i => Largar(vuelta % 3 * 5, () => QuitarAsync(cobro, $"usuario-{i}"))).ToArray();
            var reaperturas = Enumerable.Range(0, 3)
                .Select(_ => Largar((2 - vuelta % 3) * 5, () => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente)))
                .ToArray();
            largada.SetResult();

            // Un deadlock u otro error inesperado haría fallar la espera.
            await Task.WhenAll(retiros.Cast<Task>().Concat(reaperturas)).WaitAsync(Espera);

            Assert.All(retiros, x => Assert.True(x.Result.IsSuccess));
            Assert.All(
                reaperturas.Where(x => x.Result.IsFailure),
                x => Assert.Equal(AgendaErrors.SeguimientoRetiradoDeCobro, Assert.Single(x.Result.Errors))
            );
            var final = await LeerAsync(cobro);
            Assert.NotNull(final.Envio.FechaRetiro);
            Assert.Equal(
                reaperturas.Any(x => x.Result.IsSuccess) ? EstadoEntradaAgenda.Cancelada : previo,
                final.Entrada.Estado
            );
        }
    }

    [FactConBase]
    public async Task Judicial_inexistente_o_sin_envio_devuelve_error()
    {
        var sinEnvio = await CrearAsync("sin envio", conEnvio: false);

        Assert.Equal(
            ExpedienteErrors.EnvioCobroNoRegistrado,
            Assert.Single((await QuitarAsync(sinEnvio, "ana")).Errors)
        );
        Assert.Equal(
            ExpedienteErrors.NoEncontrado,
            Assert.Single((await QuitarAsync(new Cobro(-1, 0, 0, ""), "ana")).Errors)
        );
    }

    [FactConBase]
    public async Task Retiros_simultaneos_registran_uno_solo()
    {
        for (var vuelta = 0; vuelta < 10; vuelta++)
        {
            var cobro = await CrearAsync($"simultaneo {vuelta}");
            var largada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tareas = Enumerable.Range(0, 8).Select(async i =>
            {
                await largada.Task;
                return await QuitarAsync(cobro, $"usuario-{i}");
            }).ToArray();
            largada.SetResult();

            var resultados = await Task.WhenAll(tareas).WaitAsync(Espera);

            Assert.All(resultados, x => Assert.True(x.IsSuccess));
            var (fecha, usuario) = Assert.Single(
                resultados.Select(x => (x.Value!.FechaRetiro, x.Value.UsuarioRetiro)).Distinct()
            );
            var final = await LeerAsync(cobro);
            Assert.Equal((fecha, usuario), (final.Envio.FechaRetiro, final.Envio.UsuarioRetiro));
            Assert.Equal((fecha, usuario), (final.Entrada.FechaModificacion, final.Entrada.UsuarioModificacion));
            Assert.Equal((1, 1), (final.Envios, final.Generaciones));
        }
    }

    [FactConBase]
    public async Task Si_se_esta_completando_el_retiro_espera_y_la_conserva_completada()
    {
        var cobro = await CrearAsync("completar primero");
        var pausa = new InterceptorConfirmacion();

        var completar = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Completada, pausa));
        await pausa.Alcanzada.WaitAsync(Espera);
        var quitar = Task.Run(() => QuitarAsync(cobro, "ana"));
        await EsperarBloqueoAsync();
        Assert.False(quitar.IsCompleted);
        pausa.Continuar();

        Assert.True((await completar.WaitAsync(Espera)).IsSuccess);
        var respuesta = (await quitar.WaitAsync(Espera)).Value!;
        Assert.True(respuesta.Retirado);
        Assert.Equal(EstadoEntradaAgenda.Completada, respuesta.EstadoSeguimiento);
        var final = await LeerAsync(cobro);
        Assert.Equal(
            (EstadoEntradaAgenda.Completada, "agenda"),
            (final.Entrada.Estado, final.Entrada.UsuarioModificacion)
        );
    }

    [FactConBase]
    public async Task Si_se_esta_retirando_un_cambio_de_estado_espera_y_no_pisa_la_cancelacion()
    {
        var cobro = await CrearAsync("retirar primero");
        var pausa = new InterceptorConfirmacion();

        var quitar = Task.Run(() => QuitarAsync(cobro, "ana", pausa));
        await pausa.Alcanzada.WaitAsync(Espera);
        var cambiar = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.EnCurso));
        await EsperarBloqueoAsync();
        Assert.False(cambiar.IsCompleted);
        pausa.Continuar();

        Assert.True((await quitar.WaitAsync(Espera)).IsSuccess);
        Assert.Equal(
            AgendaErrors.SeguimientoRetiradoDeCobro,
            Assert.Single((await cambiar.WaitAsync(Espera)).Errors)
        );
        var final = await LeerAsync(cobro);
        Assert.Equal(
            (EstadoEntradaAgenda.Cancelada, "ana"),
            (final.Entrada.Estado, final.Entrada.UsuarioModificacion)
        );
    }

    [FactConBase]
    public async Task Si_falla_el_guardado_o_la_confirmacion_no_queda_nada_a_medias()
    {
        var cobro = await CrearAsync("rollback");
        var antes = await LeerAsync(cobro);

        // Sin usuario, la base acepta la cancelación de la entrada pero rechaza el retiro del envío.
        await Assert.ThrowsAsync<DbUpdateException>(() => QuitarAsync(cobro, null!));
        VerificarSinCambios(antes, await LeerAsync(cobro));

        // Los dos cambios ya están escritos cuando falla la confirmación.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => QuitarAsync(cobro, "ana", new InterceptorConfirmacion(falla: true))
        );
        VerificarSinCambios(antes, await LeerAsync(cobro));
        Assert.Single((await ListarAsync()).Items);

        // Después de la falla se puede retirar con normalidad.
        Assert.Equal("beto", (await QuitarAsync(cobro, "beto")).Value!.UsuarioRetiro);
    }

    [FactConBase]
    public async Task Filtro_se_combina_con_los_existentes_antes_de_contar_y_paginar()
    {
        var vencido = await CrearAsync("norte vencido");
        var vigente = await CrearAsync("norte vigente", Hoy);
        var retiradoNorte = await CrearAsync("norte retirado");
        var retiradoSur = await CrearAsync("sur retirado", Hoy);
        var retiradoDeBaja = await CrearAsync("sur retirado de baja");
        await CrearAsync("sin envio", conEnvio: false);

        foreach (var cobro in new[] { retiradoNorte, retiradoSur, retiradoDeBaja })
        {
            Assert.True((await QuitarAsync(cobro, "ana")).IsSuccess);
        }

        await using (var db = _base.CrearContexto())
        {
            Assert.True((await Expedientes(db, "ana").DarDeBajaAsync(retiradoDeBaja.ExpedienteId)).IsSuccess);
        }

        async Task Verificar(BuscarExpedientesCobroRequest filtro, params Cobro[] esperados)
        {
            var pagina = await ListarAsync(filtro);
            Assert.Equal(
                esperados.Select(x => x.ExpedienteId).Order(),
                pagina.Items.Select(x => x.ExpedienteId).Order()
            );
            Assert.Equal(esperados.Length, pagina.TotalItems);
        }

        await Verificar(new(), vencido, vigente);
        await Verificar(new() { IncluirRetirados = true }, vencido, vigente, retiradoNorte, retiradoSur);
        await Verificar(new() { SoloActivos = false }, vencido, vigente);
        await Verificar(
            new() { SoloActivos = false, IncluirRetirados = true },
            vencido, vigente, retiradoNorte, retiradoSur, retiradoDeBaja
        );
        await Verificar(new() { SeguimientoVencido = true, IncluirRetirados = true }, vencido);
        await Verificar(new() { SeguimientoVencido = false }, vigente);
        await Verificar(
            new() { SeguimientoVencido = false, IncluirRetirados = true },
            vigente, retiradoNorte, retiradoSur
        );
        await Verificar(new() { Busqueda = $"{_marca} norte" }, vencido, vigente);
        await Verificar(
            new() { Busqueda = $"{_marca} norte", IncluirRetirados = true },
            vencido, vigente, retiradoNorte
        );
        await Verificar(
            new() { Busqueda = $"{_marca} norte", IncluirRetirados = true, SeguimientoVencido = false },
            vigente, retiradoNorte
        );

        // Páginas de a uno: sin huecos por los retirados, sin repetidos y con el total filtrado.
        foreach (var (incluir, total) in new[] { (false, 2), (true, 4) })
        {
            var vistos = new List<long>();

            for (var numero = 1; numero <= total; numero++)
            {
                var pagina = await ListarAsync(new() { IncluirRetirados = incluir, Page = numero, PageSize = 1 });
                Assert.Equal((total, total, numero < total), (pagina.TotalItems, pagina.TotalPages, pagina.HasNextPage));
                vistos.Add(Assert.Single(pagina.Items).ExpedienteId);
            }

            Assert.Equal(total, vistos.Distinct().Count());
            Assert.Empty((await ListarAsync(new() { IncluirRetirados = incluir, Page = total + 1, PageSize = 1 })).Items);
        }

        // El listado y el detalle informan los mismos datos del retiro.
        var items = (await ListarAsync(new() { IncluirRetirados = true })).Items;
        var envio = items.Single(x => x.ExpedienteId == retiradoNorte.ExpedienteId).EnvioCobro;
        var detalle = (await DetalleAsync(retiradoNorte)).EnvioCobro!;
        Assert.Equal((true, "ana"), (envio.Retirado, envio.UsuarioRetiro));
        Assert.NotNull(envio.FechaRetiro);
        Assert.Equal(
            (envio.Retirado, envio.FechaRetiro, envio.UsuarioRetiro),
            (detalle.Retirado, detalle.FechaRetiro, detalle.UsuarioRetiro)
        );

        foreach (var sinRetirar in new[]
        {
            items.Single(x => x.ExpedienteId == vigente.ExpedienteId).EnvioCobro,
            (await DetalleAsync(vigente)).EnvioCobro!,
        })
        {
            Assert.Equal(
                (false, (DateTime?)null, (string?)null),
                (sinRetirar.Retirado, sinRetirar.FechaRetiro, sinRetirar.UsuarioRetiro)
            );
        }
    }

    [FactConBase]
    public async Task Editar_o_volver_a_guardar_no_reactiva_el_seguimiento()
    {
        var cobro = await CrearAsync("editado");
        var retiro = (await QuitarAsync(cobro, "ana")).Value!;

        // Sin envío, con el mismo envío y con otro: ninguno reactiva ni crea un seguimiento.
        foreach (var fecha in new DateOnly?[] { null, EnvioAntiguo, Hoy })
        {
            var antes = await LeerAsync(cobro);
            var result = await GuardarAsync(cobro, fecha);

            if (fecha == Hoy)
            {
                Assert.Equal(ExpedienteErrors.EnvioCobroYaRegistrado, Assert.Single(result.Errors));
            }
            else
            {
                Assert.True(result.IsSuccess);
                Assert.Equal(
                    (true, retiro.FechaRetiro, "ana"),
                    (result.Value!.EnvioCobro!.Retirado, result.Value.EnvioCobro.FechaRetiro, result.Value.EnvioCobro.UsuarioRetiro)
                );
            }

            var despues = await LeerAsync(cobro);
            Assert.Equal(Foto(antes), Foto(despues));
            Assert.Empty((await ListarAsync()).Items);
        }

        // Dar de baja y restaurar el judicial tampoco.
        await using var db = _base.CrearContexto();
        Assert.True((await Expedientes(db, "beto").DarDeBajaAsync(cobro.ExpedienteId)).IsSuccess);
        Assert.True((await Expedientes(db, "beto").RestaurarAsync(cobro.ExpedienteId)).IsSuccess);
        Assert.Equal(retiro.FechaRetiro, (await DetalleAsync(cobro)).EnvioCobro!.FechaRetiro);
        Assert.Empty((await ListarAsync()).Items);
    }

    [FactConBase]
    public async Task Pendientes_avisos_y_panel_dejan_de_contar_el_seguimiento()
    {
        var vencido = await CrearAsync("panel vencido");
        var proximo = await CrearAsync("panel proximo", Hoy);

        Assert.Equal(1, await ContarAvisosAsync(vencido, EstadoRecordatorioAgenda.Vencido));
        Assert.Equal(1, await ContarAvisosAsync(proximo, EstadoRecordatorioAgenda.Pendiente));
        Assert.Equal(2, await ContarPendientesAsync(vencido, proximo));
        var antes = await PanelAsync();

        Assert.True((await QuitarAsync(vencido, "ana")).IsSuccess);
        Assert.True((await QuitarAsync(proximo, "ana")).IsSuccess);

        Assert.Equal(0, await ContarAvisosAsync(vencido, null));
        Assert.Equal(0, await ContarAvisosAsync(proximo, null));
        Assert.Equal(0, await ContarPendientesAsync(vencido, proximo));

        // Los avisos siguen en el historial, sin marcarse como atendidos.
        Assert.Equal(1, await ContarAvisosAsync(vencido, EstadoRecordatorioAgenda.Vencido, soloAbiertas: false));

        var despues = await PanelAsync();
        Assert.Equal(
            (antes.Vencidos - 1, antes.Proximos - 1, antes.Hoy, antes.Atrasados),
            (despues.Vencidos, despues.Proximos, despues.Hoy, despues.Atrasados)
        );
        Assert.DoesNotContain(
            despues.ElementosProximos,
            x => x.EntradaAgendaId == vencido.EntradaId || x.EntradaAgendaId == proximo.EntradaId
        );
    }

    private static ExpedientesService Expedientes(JuridicoDbContext db, string usuario)
    {
        var actual = new UsuarioFalso(usuario);
        return new ExpedientesService(
            new ExpedienteRepository(db), new CasoRepository(db), new JuzgadoRepository(db),
            new ReglasVencimientoService(new AgendaRepository(db), actual), actual
        );
    }

    private static AgendaService Agenda(JuridicoDbContext db) =>
        new(new AgendaRepository(db), new UsuarioFalso("agenda"), new AgendaOptions());

    private async Task<Cobro> CrearAsync(string nombre, DateOnly? fechaEnvio = null, bool conEnvio = true)
    {
        var ahora = DateTime.UtcNow;
        var caratula = $"{_marca} {nombre}";
        var caso = new Caso { Titulo = caratula, FaseInterna = "PRUEBA", FechaCreacion = ahora, Activo = true };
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

        var cobro = new Cobro(expediente.ExpedienteId, caso.CasoId, 0, caratula);

        if (!conEnvio)
        {
            return cobro;
        }

        var result = await GuardarAsync(cobro, fechaEnvio ?? EnvioAntiguo);
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return cobro with { EntradaId = result.Value!.EnvioCobro!.EntradaAgendaId };
    }

    private async Task<Result<ExpedienteResponse>> GuardarAsync(Cobro cobro, DateOnly? fechaEnvio)
    {
        await using var db = _base.CrearContexto();
        return await Expedientes(db, "editor").ActualizarAsync(cobro.ExpedienteId, new ActualizarExpedienteRequest
        {
            CasoIds = new[] { cobro.CasoId }, TipoExpediente = TipoExpediente.Principal, Caratula = cobro.Caratula,
            EnvioCobro = fechaEnvio is { } fecha
                ? new RegistrarEnvioCobroRequest { TipoDocumento = TipoDocumentoCobro.Cedula, FechaEnvio = fecha }
                : null,
        });
    }

    private async Task<Result<EnvioCobroResponse>> QuitarAsync(
        Cobro cobro,
        string usuario,
        InterceptorConfirmacion? interceptor = null
    )
    {
        await using var db = CrearContexto(interceptor);
        return await Expedientes(db, usuario).QuitarDeCobroAsync(cobro.ExpedienteId);
    }

    private async Task<Result<EntradaAgendaResponse>> CambiarEstadoAsync(
        long entradaId,
        EstadoEntradaAgenda estado,
        InterceptorConfirmacion? interceptor = null
    )
    {
        await using var db = CrearContexto(interceptor);
        return await Agenda(db).CambiarEstadoAsync(entradaId, new CambiarEstadoAgendaRequest { Estado = estado });
    }

    private async Task<PagedResponse<ExpedienteCobroResponse>> ListarAsync(BuscarExpedientesCobroRequest? filtro = null)
    {
        filtro ??= new BuscarExpedientesCobroRequest();
        filtro.Busqueda ??= _marca;
        await using var db = _base.CrearContexto();
        return await Expedientes(db, "consulta").BuscarCobroAsync(filtro);
    }

    private async Task<ExpedienteDetalleResponse> DetalleAsync(Cobro cobro)
    {
        await using var db = _base.CrearContexto();
        return (await Expedientes(db, "consulta").ObtenerPorIdAsync(cobro.ExpedienteId)).Value!;
    }

    private async Task<PanelAgendaResponse> PanelAsync()
    {
        await using var db = _base.CrearContexto();
        return (await new PanelService(new PanelRepository(db)).ObtenerResumenAsync()).Agenda;
    }

    private async Task<int> ContarAvisosAsync(Cobro cobro, EstadoRecordatorioAgenda? estado, bool soloAbiertas = true)
    {
        await using var db = _base.CrearContexto();
        var servicio = new RecordatoriosAgendaService(
            new AgendaRepository(db), new RecordatoriosAgendaRepository(db), new UsuarioFalso("consulta")
        );
        var pagina = await servicio.BuscarAsync(new BuscarRecordatoriosAgendaRequest
        {
            EntradaAgendaId = cobro.EntradaId, Estado = estado, SoloEntradasAbiertas = soloAbiertas,
        });
        Assert.Equal(pagina.Items.Count, pagina.TotalItems);
        return pagina.TotalItems;
    }

    private async Task<int> ContarPendientesAsync(params Cobro[] cobros)
    {
        var total = 0;

        foreach (var cobro in cobros)
        {
            await using var db = _base.CrearContexto();
            total += (await Agenda(db).BuscarAsync(new BuscarAgendaRequest
            {
                ExpedienteId = cobro.ExpedienteId, SoloAbiertas = true,
            })).TotalItems;
        }

        return total;
    }

    private async Task<Estado> LeerAsync(Cobro cobro)
    {
        await using var db = _base.CrearContexto();
        var expediente = await db.Expedientes.AsNoTracking().SingleAsync(x => x.ExpedienteId == cobro.ExpedienteId);
        var avisos = await db.RecordatoriosAgenda.AsNoTracking()
            .Where(x => x.EntradaAgendaId == cobro.EntradaId)
            .OrderBy(x => x.RecordatorioAgendaId)
            .ToListAsync();

        return new Estado(
            await db.EnviosCobroExpedientes.AsNoTracking().SingleAsync(x => x.ExpedienteId == cobro.ExpedienteId),
            await db.EntradasAgenda.AsNoTracking().SingleAsync(x => x.EntradaAgendaId == cobro.EntradaId),
            (expediente.Activo, expediente.Caratula, expediente.FechaModificacion, expediente.UsuarioModificacion),
            avisos.Select(x => (x.RecordatorioAgendaId, x.Activo, x.Atendido, x.FechaProgramadaUtc, x.FechaModificacion)).ToArray(),
            await db.EnviosCobroExpedientes.CountAsync(x => x.ExpedienteId == cobro.ExpedienteId),
            await db.AgendaGeneracionesReglas.CountAsync(x => x.ExpedienteOrigenId == cobro.ExpedienteId)
        );
    }

    private static void VerificarSinCambios(Estado antes, Estado despues)
    {
        Assert.Equal(Foto(antes), Foto(despues));
        Assert.Equal(antes.Expediente, despues.Expediente);
        Assert.Equal(antes.Avisos, despues.Avisos);
    }

    // Envío, entrada y cantidades, sin el judicial: una edición sí cambia su auditoría.
    private static object Foto(Estado x) => (
        (x.Envio.EnvioCobroExpedienteId, x.Envio.Activo, x.Envio.TipoDocumento, x.Envio.FechaEnvio),
        (x.Envio.FechaRetiro, x.Envio.UsuarioRetiro, x.Envio.FechaModificacion, x.Envio.UsuarioModificacion),
        (x.Entrada.EntradaAgendaId, x.Entrada.Estado, x.Entrada.FechaModificacion, x.Entrada.UsuarioModificacion),
        (x.Envios, x.Generaciones)
    );

    // Espera hasta que otra sesión de esta base quede frenada por un bloqueo.
    private async Task EsperarBloqueoAsync()
    {
        await using var db = _base.CrearContexto();
        var limite = DateTime.UtcNow + Espera;

        while (DateTime.UtcNow < limite)
        {
            var enEspera = await db.Database
                .SqlQuery<int>(
                    $"""
                    SELECT count(*)::int AS "Value" FROM pg_stat_activity
                    WHERE datname = current_database() AND wait_event_type = 'Lock'
                    """
                )
                .SingleAsync();

            if (enEspera > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("Ninguna sesión quedó esperando un bloqueo.");
    }

    private static JuridicoDbContext CrearContexto(InterceptorConfirmacion? interceptor)
    {
        var opciones = new DbContextOptionsBuilder<JuridicoDbContext>().UseNpgsql(BaseAislada.CadenaConexion!);

        if (interceptor is not null)
        {
            opciones.AddInterceptors(interceptor);
        }

        return new JuridicoDbContext(opciones.Options);
    }

    private sealed record Cobro(long ExpedienteId, long CasoId, long EntradaId, string Caratula);

    private sealed record Estado(
        EnvioCobroExpediente Envio,
        EntradaAgenda Entrada,
        (bool, string, DateTime?, string?) Expediente,
        (long, bool, bool, DateTime, DateTime?)[] Avisos,
        int Envios,
        int Generaciones
    );

    // Justo antes de confirmar, con todo escrito: falla o espera a que la prueba continúe.
    private sealed class InterceptorConfirmacion : DbTransactionInterceptor
    {
        private readonly bool _falla;
        private readonly TaskCompletionSource _alcanzada = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _continuar = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public InterceptorConfirmacion(bool falla = false)
        {
            _falla = falla;
        }

        public Task Alcanzada => _alcanzada.Task;

        public void Continuar() => _continuar.TrySetResult();

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            if (_falla)
            {
                throw new InvalidOperationException("Falla simulada al confirmar.");
            }

            _alcanzada.TrySetResult();
            // Con límite: si la prueba falla antes, no deja el bloqueo tomado.
            await _continuar.Task.WaitAsync(Espera, cancellationToken);
            return result;
        }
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
