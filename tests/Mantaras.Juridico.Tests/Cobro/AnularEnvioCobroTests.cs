using System.Data.Common;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Cobro;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Expedientes;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Panel.Responses;
using Mantaras.Juridico.Application.Features.Panel.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Mantaras.Juridico.Tests.Cobro;

// Anulación de un envío con los servicios, las transacciones y los bloqueos reales.
// Cada operación usa su propio contexto, como cada solicitud de la API.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class AnularEnvioCobroTests : IAsyncLifetime
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(20);

    private readonly BaseAislada _base;
    private readonly Cobros _cobros;

    public AnularEnvioCobroTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
        _cobros = new Cobros(baseAislada, "ANULAR");
    }

    private static DateOnly Hoy => Cobros.Hoy;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _cobros.LimpiarAsync();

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
            var respuesta = (await AnularAsync(cobro, "ana", "  Cédula mal cargada  ")).Value!;
            var despues = await LeerAsync(cobro);

            Assert.Equal(EstadoEnvioCobro.Anulado, respuesta.Estado);
            Assert.True(respuesta.Anulado);
            Assert.False(respuesta.Retirado);
            Assert.Equal(("ana", "Cédula mal cargada"), (respuesta.UsuarioAnulacion, respuesta.MotivoAnulacion));
            Assert.Equal(EstadoEntradaAgenda.Cancelada, respuesta.EstadoSeguimiento);
            Assert.False(respuesta.SeguimientoVencido);

            // La fecha de la respuesta es la guardada, sin diferencias de precisión.
            Assert.Equal(respuesta.FechaAnulacion, despues.Envio.FechaAnulacion);
            Assert.InRange(DateTime.UtcNow - respuesta.FechaAnulacion!.Value, TimeSpan.Zero, TimeSpan.FromMinutes(1));

            // La cancelación queda con la misma auditoría que la anulación.
            Assert.Equal(
                (EstadoEntradaAgenda.Cancelada, (DateTime?)respuesta.FechaAnulacion, "ana"),
                (despues.Entrada.Estado, despues.Entrada.FechaModificacion, despues.Entrada.UsuarioModificacion)
            );

            // Se conservan el envío, su plazo, el judicial, la generación, las fechas y los avisos.
            Assert.True(despues.Envio.Activo);
            Assert.Equal(
                (antes.Envio.TipoDocumento, antes.Envio.FechaEnvio, antes.Envio.PlazoCantidad, antes.Envio.PlazoTipoDias,
                    antes.Envio.FechaCreacion, antes.Envio.UsuarioCreacion),
                (despues.Envio.TipoDocumento, despues.Envio.FechaEnvio, despues.Envio.PlazoCantidad, despues.Envio.PlazoTipoDias,
                    despues.Envio.FechaCreacion, despues.Envio.UsuarioCreacion)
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

            var respuesta = (await AnularAsync(cobro, "ana")).Value!;
            var despues = await LeerAsync(cobro);

            Assert.True(respuesta.Anulado);
            Assert.Null(respuesta.MotivoAnulacion);
            Assert.Equal(estado, respuesta.EstadoSeguimiento);
            Assert.Equal(
                (antes.Entrada.Estado, antes.Entrada.FechaModificacion, "agenda"),
                (despues.Entrada.Estado, despues.Entrada.FechaModificacion, despues.Entrada.UsuarioModificacion)
            );
            Assert.Equal("ana", despues.Envio.UsuarioAnulacion);
        }
    }

    [FactConBase]
    public async Task Repetir_no_cambia_nada()
    {
        var cobro = await CrearAsync("repetido");
        var primera = (await AnularAsync(cobro, "ana", "primero")).Value!;
        var antes = await LeerAsync(cobro);

        var segunda = (await AnularAsync(cobro, "beto", "segundo")).Value!;

        Assert.Equal(
            (primera.FechaAnulacion, "ana", "primero"),
            (segunda.FechaAnulacion, segunda.UsuarioAnulacion, segunda.MotivoAnulacion)
        );
        VerificarSinCambios(antes, await LeerAsync(cobro));
    }

    [FactConBase]
    public async Task No_se_puede_reabrir_un_seguimiento_anulado_ni_uno_retirado_y_el_historial_se_consulta()
    {
        // Anulado con la entrada abierta (la cancela), completada y cancelada; y un retirado histórico.
        var casos = new List<(Cobro Cobro, string Nombre)>();
        foreach (var previo in new[]
        {
            EstadoEntradaAgenda.Pendiente, EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada,
        })
        {
            var cobro = await CrearAsync($"reabrir {previo}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, previo)).IsSuccess);
            Assert.True((await AnularAsync(cobro, "ana")).IsSuccess);
            casos.Add((cobro, $"anulado {previo}"));
        }

        var retirado = await CrearAsync("retirado historico");
        await _cobros.ConvertirEnHistoricoRetiradoAsync(retirado.EnvioId);
        casos.Add((retirado, "retirado"));

        foreach (var (cobro, nombre) in casos)
        {
            var antes = await LeerAsync(cobro);

            foreach (var estado in CriteriosAgenda.EstadosAbiertos)
            {
                var error = Assert.Single((await CambiarEstadoAsync(cobro.EntradaId, estado)).Errors);
                Assert.Equal(AgendaErrors.SeguimientoRetiradoDeCobro, error);
                VerificarSinCambios(antes, await LeerAsync(cobro));
            }

            // Repetir el estado actual sigue siendo válido y no cambia nada.
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, antes.Entrada.Estado)).IsSuccess, nombre);
            VerificarSinCambios(antes, await LeerAsync(cobro));

            // El historial se consulta igual, sin ofrecer la reapertura.
            await using var db = _base.CrearContexto();
            var detalle = (await Cobros.Agenda(db).ObtenerPorIdAsync(cobro.EntradaId)).Value!;
            Assert.Equal(antes.Entrada.Estado, detalle.Estado);
            Assert.Empty(detalle.TransicionesPermitidas);
            Assert.False(detalle.PuedePosponer);
            Assert.Equal(1, await ContarAvisosAsync(cobro, null, soloAbiertas: false));
        }
    }

    [FactConBase]
    public async Task Un_seguimiento_cerrado_de_un_envio_vigente_se_puede_reabrir()
    {
        var anulado = await CrearAsync("anulado");
        Assert.True((await AnularAsync(anulado, "ana")).IsSuccess);

        foreach (var estado in new[] { EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada })
        {
            var cobro = await CrearAsync($"vigente {estado}");
            var cerrada = (await CambiarEstadoAsync(cobro.EntradaId, estado)).Value!;
            Assert.Equal(new[] { EstadoEntradaAgenda.Pendiente }, cerrada.TransicionesPermitidas);

            var reabierta = (await CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente)).Value!;
            Assert.Equal(EstadoEntradaAgenda.Pendiente, reabierta.Estado);
        }
    }

    [FactConBase]
    public async Task Si_se_esta_anulando_la_reapertura_espera_y_se_rechaza()
    {
        foreach (var previo in new[]
        {
            EstadoEntradaAgenda.EnCurso, EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada,
        })
        {
            var cobro = await CrearAsync($"anulacion y reapertura {previo}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, previo)).IsSuccess);
            var pausa = new InterceptorConfirmacion();

            var anular = Task.Run(() => AnularAsync(cobro, "ana", interceptor: pausa));
            await pausa.Alcanzada.WaitAsync(Espera);
            var reabrir = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente));
            await EsperarBloqueoAsync();
            Assert.False(reabrir.IsCompleted);
            pausa.Continuar();

            Assert.True((await anular.WaitAsync(Espera)).IsSuccess);
            Assert.Equal(
                AgendaErrors.SeguimientoRetiradoDeCobro,
                Assert.Single((await reabrir.WaitAsync(Espera)).Errors)
            );
            var final = await LeerAsync(cobro);
            Assert.Equal("ana", final.Envio.UsuarioAnulacion);
            Assert.Equal(
                previo == EstadoEntradaAgenda.EnCurso ? EstadoEntradaAgenda.Cancelada : previo,
                final.Entrada.Estado
            );
        }
    }

    [FactConBase]
    public async Task Si_se_esta_reabriendo_la_anulacion_espera_y_la_cancela()
    {
        foreach (var previo in new[] { EstadoEntradaAgenda.Completada, EstadoEntradaAgenda.Cancelada })
        {
            var cobro = await CrearAsync($"reapertura y anulacion {previo}");
            Assert.True((await CambiarEstadoAsync(cobro.EntradaId, previo)).IsSuccess);
            var pausa = new InterceptorConfirmacion();

            var reabrir = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente, pausa));
            await pausa.Alcanzada.WaitAsync(Espera);
            var anular = Task.Run(() => AnularAsync(cobro, "ana"));
            await EsperarBloqueoAsync();
            Assert.False(anular.IsCompleted);
            pausa.Continuar();

            Assert.True((await reabrir.WaitAsync(Espera)).IsSuccess);
            Assert.Equal(EstadoEntradaAgenda.Cancelada, (await anular.WaitAsync(Espera)).Value!.EstadoSeguimiento);
            var final = await LeerAsync(cobro);
            Assert.Equal(
                (EstadoEntradaAgenda.Cancelada, "ana"),
                (final.Entrada.Estado, final.Entrada.UsuarioModificacion)
            );
        }
    }

    [FactConBase]
    public async Task Carreras_entre_anulacion_y_reapertura_nunca_dejan_abierto_un_anulado()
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

            var anulaciones = Enumerable.Range(0, 2)
                .Select(i => Largar(vuelta % 3 * 5, () => AnularAsync(cobro, $"usuario-{i}"))).ToArray();
            var reaperturas = Enumerable.Range(0, 3)
                .Select(_ => Largar((2 - vuelta % 3) * 5, () => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Pendiente)))
                .ToArray();
            largada.SetResult();

            await Task.WhenAll(anulaciones.Cast<Task>().Concat(reaperturas)).WaitAsync(Espera);

            Assert.All(anulaciones, x => Assert.True(x.Result.IsSuccess));
            Assert.All(
                reaperturas.Where(x => x.Result.IsFailure),
                x => Assert.Equal(AgendaErrors.SeguimientoRetiradoDeCobro, Assert.Single(x.Result.Errors))
            );
            var final = await LeerAsync(cobro);
            Assert.NotNull(final.Envio.FechaAnulacion);
            Assert.Equal(
                reaperturas.Any(x => x.Result.IsSuccess) ? EstadoEntradaAgenda.Cancelada : previo,
                final.Entrada.Estado
            );
        }
    }

    [FactConBase]
    public async Task Envio_inexistente_o_retirado_devuelve_error_sin_cambiar_nada()
    {
        Assert.Equal(
            CobroErrors.EnvioNoEncontrado,
            Assert.Single((await AnularAsync(new Cobro(0, 0, -1, 0), "ana")).Errors)
        );

        // Los retirados son historial: no se anulan, no se reactivan y no generan seguimiento.
        var retirado = await CrearAsync("retirado");
        await _cobros.ConvertirEnHistoricoRetiradoAsync(retirado.EnvioId);
        var antes = await LeerAsync(retirado);

        Assert.Equal(CobroErrors.EnvioRetirado, Assert.Single((await AnularAsync(retirado, "ana")).Errors));
        VerificarSinCambios(antes, await LeerAsync(retirado));
        Assert.Null((await LeerAsync(retirado)).Envio.FechaAnulacion);
    }

    [FactConBase]
    public async Task Anulaciones_simultaneas_registran_una_sola()
    {
        for (var vuelta = 0; vuelta < 10; vuelta++)
        {
            var cobro = await CrearAsync($"simultaneo {vuelta}");
            var largada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tareas = Enumerable.Range(0, 8).Select(async i =>
            {
                await largada.Task;
                return await AnularAsync(cobro, $"usuario-{i}");
            }).ToArray();
            largada.SetResult();

            var resultados = await Task.WhenAll(tareas).WaitAsync(Espera);

            Assert.All(resultados, x => Assert.True(x.IsSuccess));
            var (fecha, usuario) = Assert.Single(
                resultados.Select(x => (x.Value!.FechaAnulacion, x.Value.UsuarioAnulacion)).Distinct()
            );
            var final = await LeerAsync(cobro);
            Assert.Equal((fecha, usuario), (final.Envio.FechaAnulacion, final.Envio.UsuarioAnulacion));
            Assert.Equal((fecha, usuario), (final.Entrada.FechaModificacion, final.Entrada.UsuarioModificacion));
            Assert.Equal((1, 1), (final.Envios, final.Generaciones));
        }
    }

    [FactConBase]
    public async Task Si_se_esta_completando_la_anulacion_espera_y_la_conserva_completada()
    {
        var cobro = await CrearAsync("completar primero");
        var pausa = new InterceptorConfirmacion();

        var completar = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.Completada, pausa));
        await pausa.Alcanzada.WaitAsync(Espera);
        var anular = Task.Run(() => AnularAsync(cobro, "ana"));
        await EsperarBloqueoAsync();
        Assert.False(anular.IsCompleted);
        pausa.Continuar();

        Assert.True((await completar.WaitAsync(Espera)).IsSuccess);
        var respuesta = (await anular.WaitAsync(Espera)).Value!;
        Assert.True(respuesta.Anulado);
        Assert.Equal(EstadoEntradaAgenda.Completada, respuesta.EstadoSeguimiento);
        var final = await LeerAsync(cobro);
        Assert.Equal(
            (EstadoEntradaAgenda.Completada, "agenda"),
            (final.Entrada.Estado, final.Entrada.UsuarioModificacion)
        );
    }

    [FactConBase]
    public async Task Si_se_esta_anulando_un_cambio_de_estado_espera_y_no_pisa_la_cancelacion()
    {
        var cobro = await CrearAsync("anular primero");
        var pausa = new InterceptorConfirmacion();

        var anular = Task.Run(() => AnularAsync(cobro, "ana", interceptor: pausa));
        await pausa.Alcanzada.WaitAsync(Espera);
        var cambiar = Task.Run(() => CambiarEstadoAsync(cobro.EntradaId, EstadoEntradaAgenda.EnCurso));
        await EsperarBloqueoAsync();
        Assert.False(cambiar.IsCompleted);
        pausa.Continuar();

        Assert.True((await anular.WaitAsync(Espera)).IsSuccess);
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

        // Sin usuario, la base acepta la cancelación de la entrada pero rechaza la anulación del envío.
        await Assert.ThrowsAsync<DbUpdateException>(() => AnularAsync(cobro, null!));
        VerificarSinCambios(antes, await LeerAsync(cobro));

        // Los dos cambios ya están escritos cuando falla la confirmación.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AnularAsync(cobro, "ana", interceptor: new InterceptorConfirmacion(falla: true))
        );
        VerificarSinCambios(antes, await LeerAsync(cobro));

        // Después de la falla se puede anular con normalidad.
        Assert.Equal("beto", (await AnularAsync(cobro, "beto")).Value!.UsuarioAnulacion);
    }

    [FactConBase]
    public async Task Anular_un_envio_no_afecta_a_los_demas_y_se_puede_registrar_otro()
    {
        var escenario = await _cobros.CrearAsync("varios");
        var cedula = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-10), plazo: 30);
        var oficio = (await _cobros.RegistrarAsync(
            escenario.SentenciaId, escenario.ExpedienteId, Hoy.AddDays(-5), 120,
            documento: TipoDocumentoCobro.Oficio
        )).Value.Envio;
        var otro = new Cobro(escenario.ExpedienteId, escenario.SentenciaId, oficio.EnvioCobroExpedienteId, oficio.EntradaAgendaId);
        var antesOficio = await LeerAsync(otro);

        var anulado = (await AnularAsync(
            new Cobro(escenario.ExpedienteId, escenario.SentenciaId, cedula.EnvioCobroExpedienteId, cedula.EntradaAgendaId),
            "ana"
        )).Value!;

        Assert.Equal(EstadoEnvioCobro.Anulado, anulado.Estado);
        VerificarSinCambios(antesOficio, await LeerAsync(otro));

        // Un envío nuevo con los mismos datos del anulado es otro envío, con su propio seguimiento.
        var nuevo = (await _cobros.RegistrarAsync(
            escenario.SentenciaId, escenario.ExpedienteId, Hoy.AddDays(-10), 30, TipoDiasPlazoCobro.Judiciales
        )).Value;
        Assert.True(nuevo.Creado);
        Assert.NotEqual(cedula.EntradaAgendaId, nuevo.Envio.EntradaAgendaId);
        Assert.Equal(EstadoEnvioCobro.Vigente, nuevo.Envio.Estado);

        await using var db = _base.CrearContexto();
        var historial = (await Cobros.Servicio(db, "consulta").ListarEnviosDeAdministrativoAsync(escenario.SentenciaId)).Value!;
        Assert.Equal(
            new[]
            {
                (oficio.EnvioCobroExpedienteId, EstadoEnvioCobro.Vigente),
                (nuevo.Envio.EnvioCobroExpedienteId, EstadoEnvioCobro.Vigente),
                (cedula.EnvioCobroExpedienteId, EstadoEnvioCobro.Anulado),
            },
            historial.Select(x => (x.EnvioCobroExpedienteId, x.Estado)).ToArray()
        );
    }

    [FactConBase]
    public async Task Editar_el_judicial_no_reactiva_un_envio_anulado()
    {
        var cobro = await CrearAsync("editado");
        var anulado = (await AnularAsync(cobro, "ana")).Value!;
        var antes = await LeerAsync(cobro);

        await using (var db = _base.CrearContexto())
        {
            var conEnvio = await GuardarAsync(db, cobro, new RegistrarEnvioCobroRequest
            {
                TipoDocumento = TipoDocumentoCobro.Cedula, FechaEnvio = Hoy,
            });
            // Contrato anterior: el judicial ya tiene un envío (anulado) con otros datos.
            Assert.Equal(ExpedienteErrors.EnvioCobroYaRegistrado, Assert.Single(conEnvio.Errors));
        }

        await using (var db = _base.CrearContexto())
        {
            var sinEnvio = await GuardarAsync(db, cobro, null);
            Assert.True(sinEnvio.IsSuccess);
            Assert.False(sinEnvio.Value!.EnCobro);
            Assert.Equal(anulado.FechaAnulacion, sinEnvio.Value.EnvioCobro!.FechaAnulacion);
            // Para el contrato anterior, el anulado se informa como retirado.
            Assert.Equal(
                (true, anulado.FechaAnulacion, "ana", EstadoEnvioCobro.Anulado),
                (sinEnvio.Value.EnvioCobro.Retirado, sinEnvio.Value.EnvioCobro.FechaRetiro,
                    sinEnvio.Value.EnvioCobro.UsuarioRetiro, sinEnvio.Value.EnvioCobro.Estado)
            );
        }

        Assert.Equal(Foto(antes), Foto(await LeerAsync(cobro)));

        // Dar de baja y restaurar el judicial tampoco.
        await using (var db = _base.CrearContexto())
        {
            Assert.True((await Cobros.Expedientes(db, "beto").DarDeBajaAsync(cobro.ExpedienteId)).IsSuccess);
            Assert.True((await Cobros.Expedientes(db, "beto").RestaurarAsync(cobro.ExpedienteId)).IsSuccess);
        }

        Assert.Equal(Foto(antes), Foto(await LeerAsync(cobro)));
    }

    [FactConBase]
    public async Task Pendientes_avisos_y_panel_dejan_de_contar_el_seguimiento()
    {
        var vencido = await CrearAsync("panel vencido");
        var proximo = await CrearAsync("panel proximo", Hoy);

        Assert.Equal(1, await ContarAvisosAsync(vencido, EstadoRecordatorioAgenda.Vencido));
        Assert.Equal(1, await ContarAvisosAsync(proximo, EstadoRecordatorioAgenda.Pendiente));
        var antes = await PanelAsync();

        Assert.True((await AnularAsync(vencido, "ana")).IsSuccess);
        Assert.True((await AnularAsync(proximo, "ana")).IsSuccess);

        Assert.Equal(0, await ContarAvisosAsync(vencido, null));
        Assert.Equal(0, await ContarAvisosAsync(proximo, null));

        // Los avisos siguen en el historial, sin marcarse como atendidos.
        Assert.Equal(1, await ContarAvisosAsync(vencido, EstadoRecordatorioAgenda.Vencido, soloAbiertas: false));

        var despues = await PanelAsync();
        Assert.Equal(
            (antes.Vencidos - 1, antes.Proximos - 1, antes.Hoy, antes.Atrasados),
            (despues.Vencidos, despues.Proximos, despues.Hoy, despues.Atrasados)
        );
    }

    // Un envío vigente en el administrativo SENTENCIA JUDICIAL de un judicial nuevo.
    // Sin fecha: hace un año (seguimiento de 120 días judiciales ya vencido).
    private async Task<Cobro> CrearAsync(string nombre, DateOnly? fechaEnvio = null)
    {
        var escenario = await _cobros.CrearAsync(nombre);
        var envio = await _cobros.RegistrarOkAsync(escenario, fechaEnvio);
        return new Cobro(escenario.ExpedienteId, escenario.SentenciaId, envio.EnvioCobroExpedienteId, envio.EntradaAgendaId);
    }

    private static async Task<Result<ExpedienteResponse>> GuardarAsync(
        JuridicoDbContext db,
        Cobro cobro,
        RegistrarEnvioCobroRequest? envio
    )
    {
        var actual = await db.Expedientes.AsNoTracking()
            .Include(x => x.Casos)
            .SingleAsync(x => x.ExpedienteId == cobro.ExpedienteId);

        return await Cobros.Expedientes(db, "editor").ActualizarAsync(cobro.ExpedienteId, new ActualizarExpedienteRequest
        {
            CasoIds = actual.Casos.Select(x => x.CasoId).ToArray(),
            TipoExpediente = TipoExpediente.Principal,
            Caratula = actual.Caratula,
            EnvioCobro = envio,
        });
    }

    private async Task<Result<EnvioCobroResponse>> AnularAsync(
        Cobro cobro,
        string usuario,
        string? motivo = null,
        InterceptorConfirmacion? interceptor = null
    )
    {
        await using var db = CrearContexto(interceptor);
        return await Cobros.Servicio(db, usuario).AnularEnvioAsync(
            cobro.EnvioId,
            new AnularEnvioCobroRequest { Motivo = motivo }
        );
    }

    private async Task<Result<EntradaAgendaResponse>> CambiarEstadoAsync(
        long entradaId,
        EstadoEntradaAgenda estado,
        InterceptorConfirmacion? interceptor = null
    )
    {
        await using var db = CrearContexto(interceptor);
        return await Cobros.Agenda(db).CambiarEstadoAsync(entradaId, new CambiarEstadoAgendaRequest { Estado = estado });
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
            new AgendaRepository(db), new RecordatoriosAgendaRepository(db), new UsuarioDePrueba("consulta")
        );
        var pagina = await servicio.BuscarAsync(new BuscarRecordatoriosAgendaRequest
        {
            EntradaAgendaId = cobro.EntradaId, Estado = estado, SoloEntradasAbiertas = soloAbiertas,
        });
        Assert.Equal(pagina.Items.Count, pagina.TotalItems);
        return pagina.TotalItems;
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
            await db.EnviosCobroExpedientes.AsNoTracking().SingleAsync(x => x.EnvioCobroExpedienteId == cobro.EnvioId),
            await db.EntradasAgenda.AsNoTracking().SingleAsync(x => x.EntradaAgendaId == cobro.EntradaId),
            (expediente.Activo, expediente.Caratula),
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

    private static object Foto(Estado x) => (
        (x.Envio.EnvioCobroExpedienteId, x.Envio.Activo, x.Envio.TipoDocumento, x.Envio.FechaEnvio, x.Envio.PlazoCantidad),
        (x.Envio.FechaRetiro, x.Envio.UsuarioRetiro, x.Envio.FechaAnulacion, x.Envio.UsuarioAnulacion, x.Envio.MotivoAnulacion),
        (x.Envio.FechaModificacion, x.Envio.UsuarioModificacion),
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

    private sealed record Cobro(long ExpedienteId, long CasoId, long EnvioId, long EntradaId);

    private sealed record Estado(
        EnvioCobroExpediente Envio,
        EntradaAgenda Entrada,
        (bool, string) Expediente,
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
            await _continuar.Task.WaitAsync(Espera, cancellationToken);
            return result;
        }
    }
}
