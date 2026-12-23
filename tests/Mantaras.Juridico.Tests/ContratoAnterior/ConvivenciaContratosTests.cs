using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Expedientes;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Tests.Cobro;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.ContratoAnterior;

// El contrato anterior (por judicial) y el nuevo (por administrativo) sobre los mismos datos.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class ConvivenciaContratosTests : IAsyncLifetime
{
    private readonly BaseAislada _base;
    private readonly Cobros _cobros;

    public ConvivenciaContratosTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
        _cobros = new Cobros(baseAislada, "CONVIVENCIA");
    }

    private static DateOnly Hoy => Cobros.Hoy;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _cobros.LimpiarAsync();

    [FactConBase]
    public async Task Put_con_envio_se_atribuye_al_unico_sentencia_o_al_unico_administrativo()
    {
        var conSentencia = await _cobros.CrearAsync("con sentencia");
        var sinSentencia = await _cobros.CrearAsync("sin sentencia", conSentencia: false);

        foreach (var (escenario, esperado) in new[] { (conSentencia, conSentencia.SentenciaId), (sinSentencia, sinSentencia.OriginalId) })
        {
            var result = await PutAsync(escenario.ExpedienteId, Hoy.AddDays(-3));
            Assert.True(result.IsSuccess, string.Join(",", result.Errors.Select(x => x.Code)));
            var envio = result.Value!.EnvioCobro!;
            Assert.Equal((esperado, EstadoEnvioCobro.Vigente, false), (envio.CasoId, envio.Estado, envio.Retirado));

            // Queda con el plazo de la regla al registrar, no como histórico.
            Assert.Equal((120, TipoDiasPlazoCobro.Judiciales), (envio.Plazo!.Cantidad, envio.Plazo.TipoDias));

            // Es visible por el contrato nuevo, en la fila del administrativo al que se atribuyó.
            var envios = await ListarDeAdministrativoAsync(esperado);
            Assert.Equal(envio.EnvioCobroExpedienteId, Assert.Single(envios).EnvioCobroExpedienteId);

            // Repetir el PUT no crea otro envío.
            Assert.Equal(envio.EnvioCobroExpedienteId, (await PutAsync(escenario.ExpedienteId, Hoy.AddDays(-3))).Value!.EnvioCobro!.EnvioCobroExpedienteId);
            Assert.Single(await ListarDeAdministrativoAsync(esperado));
        }
    }

    [FactConBase]
    public async Task Put_con_envio_rechaza_si_el_administrativo_es_ambiguo()
    {
        // Dos SENTENCIA JUDICIAL vinculados, o ningún SENTENCIA y varios administrativos.
        var dosSentencias = await _cobros.CrearAsync("dos sentencias");
        await VincularCasoAsync(dosSentencias.ExpedienteId, "otra sentencia", sentencia: true);
        var dosComunes = await _cobros.CrearAsync("dos comunes", conSentencia: false);
        await VincularCasoAsync(dosComunes.ExpedienteId, "otro comun", sentencia: false);

        foreach (var escenario in new[] { dosSentencias, dosComunes })
        {
            var caratulaAntes = await CaratulaAsync(escenario.ExpedienteId);
            var result = await PutAsync(escenario.ExpedienteId, Hoy.AddDays(-3), caratula: "editada");
            Assert.Equal(ExpedienteErrors.EnvioCobroAdministrativoAmbiguo, Assert.Single(result.Errors));

            // No registra nada ni guarda el resto de la edición.
            Assert.Empty(await EnviosAsync(escenario.ExpedienteId));
            Assert.Equal(caratulaAntes, await CaratulaAsync(escenario.ExpedienteId));
            await using var db = _base.CrearContexto();
            Assert.False(await db.AgendaGeneracionesReglas.AnyAsync(x => x.ExpedienteOrigenId == escenario.ExpedienteId));
        }

        // Un SENTENCIA y varios administrativos comunes no es ambiguo: va al SENTENCIA.
        var conSentencia = await _cobros.CrearAsync("sentencia y dos comunes");
        await VincularCasoAsync(conSentencia.ExpedienteId, "otro comun", sentencia: false);
        Assert.Equal(conSentencia.SentenciaId, (await PutAsync(conSentencia.ExpedienteId, Hoy)).Value!.EnvioCobro!.CasoId);

        // El circuito nuevo sí puede registrar en el administrativo elegido, y después el PUT
        // con los mismos datos del envío visible no cambia nada.
        var nuevo = await _cobros.RegistrarOkAsync(dosSentencias, Hoy.AddDays(-3));
        var repetido = await PutAsync(dosSentencias.ExpedienteId, nuevo.FechaEnvio, nuevo.TipoDocumento);
        Assert.Equal(nuevo.EnvioCobroExpedienteId, repetido.Value!.EnvioCobro!.EnvioCobroExpedienteId);
    }

    [FactConBase]
    public async Task Put_con_otro_envio_rechaza_aunque_el_existente_este_anulado()
    {
        var escenario = await _cobros.CrearAsync("anulado");
        var nuevo = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-10));

        Assert.Equal(ExpedienteErrors.EnvioCobroYaRegistrado, Assert.Single((await PutAsync(escenario.ExpedienteId, Hoy)).Errors));

        await using (var db = _base.CrearContexto())
        {
            await Cobros.Servicio(db, "ana").AnularEnvioAsync(nuevo.EnvioCobroExpedienteId, new AnularEnvioCobroRequest());
        }

        Assert.Equal(ExpedienteErrors.EnvioCobroYaRegistrado, Assert.Single((await PutAsync(escenario.ExpedienteId, Hoy)).Errors));
        Assert.Single(await ListarDeAdministrativoAsync(escenario.SentenciaId));
    }

    [FactConBase]
    public async Task Listado_anterior_informa_el_anulado_como_retirado()
    {
        var escenario = await _cobros.CrearAsync("listado");
        var envio = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-2));

        Assert.Equal(escenario.ExpedienteId, Assert.Single(await ListadoAnteriorAsync(false)).ExpedienteId);

        await using (var db = _base.CrearContexto())
        {
            await Cobros.Servicio(db, "ana").AnularEnvioAsync(envio.EnvioCobroExpedienteId, new AnularEnvioCobroRequest());
        }

        Assert.Empty(await ListadoAnteriorAsync(false));
        var fila = Assert.Single(await ListadoAnteriorAsync(true));
        Assert.Equal(
            (true, "ana", EstadoEnvioCobro.Anulado, true),
            (fila.EnvioCobro.Retirado, fila.EnvioCobro.UsuarioRetiro, fila.EnvioCobro.Estado, fila.EnvioCobro.Anulado)
        );

        // Quitar de cobro un judicial que solo tiene anulados no cambia nada.
        var antes = await EnviosAsync(escenario.ExpedienteId);
        await using (var db = _base.CrearContexto())
        {
            Assert.True((await Cobros.Expedientes(db, "beto").QuitarDeCobroAsync(escenario.ExpedienteId)).IsSuccess);
        }

        Assert.Equal(antes, await EnviosAsync(escenario.ExpedienteId));
    }

    [FactConBase]
    public async Task Quitar_de_cobro_con_varios_vigentes_rechaza_y_con_uno_lo_retira()
    {
        var escenario = await _cobros.CrearAsync("quitar");
        var a = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-5), plazo: 30);
        var b = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-2), plazo: 30);
        var anulado = await _cobros.RegistrarOkAsync(escenario, Hoy.AddDays(-1), plazo: 30);
        await using (var db = _base.CrearContexto())
        {
            await Cobros.Servicio(db, "ana").AnularEnvioAsync(anulado.EnvioCobroExpedienteId, new AnularEnvioCobroRequest());
        }

        // Dos vigentes: no se elige por el usuario, se rechaza sin tocar envíos ni seguimientos.
        var antes = await EnviosAsync(escenario.ExpedienteId);
        await using (var db = _base.CrearContexto())
        {
            var result = await Cobros.Expedientes(db, "beto").QuitarDeCobroAsync(escenario.ExpedienteId);
            Assert.Equal(ExpedienteErrors.QuitarDeCobroVariosEnvios, Assert.Single(result.Errors));
        }

        Assert.Equal(antes, await EnviosAsync(escenario.ExpedienteId));
        var envios = (await ListarDeAdministrativoAsync(escenario.SentenciaId)).ToDictionary(x => x.EnvioCobroExpedienteId);
        Assert.All(new[] { a, b }, x => Assert.Equal(
            (EstadoEnvioCobro.Vigente, EstadoEntradaAgenda.Pendiente),
            (envios[x.EnvioCobroExpedienteId].Estado, envios[x.EnvioCobroExpedienteId].EstadoSeguimiento)));

        // Con uno solo vigente, quitar lo retira; el anulado conserva su anulación.
        await using (var db = _base.CrearContexto())
        {
            await Cobros.Servicio(db, "ana").AnularEnvioAsync(a.EnvioCobroExpedienteId, new AnularEnvioCobroRequest());
        }

        await using (var db = _base.CrearContexto())
        {
            var result = await Cobros.Expedientes(db, "beto").QuitarDeCobroAsync(escenario.ExpedienteId);
            Assert.True(result.IsSuccess, string.Join(",", result.Errors.Select(x => x.Code)));
            Assert.Equal((b.EnvioCobroExpedienteId, true, "beto"), (result.Value!.EnvioCobroExpedienteId, result.Value.Retirado, result.Value.UsuarioRetiro));
        }

        envios = (await ListarDeAdministrativoAsync(escenario.SentenciaId)).ToDictionary(x => x.EnvioCobroExpedienteId);
        Assert.Equal((EstadoEnvioCobro.Retirado, EstadoEntradaAgenda.Cancelada), (envios[b.EnvioCobroExpedienteId].Estado, envios[b.EnvioCobroExpedienteId].EstadoSeguimiento));
        Assert.All(new[] { a, anulado }, x => Assert.Equal(
            (EstadoEnvioCobro.Anulado, (DateTime?)null),
            (envios[x.EnvioCobroExpedienteId].Estado, envios[x.EnvioCobroExpedienteId].FechaRetiro)));

        // El listado anterior muestra el envío recién retirado, no el anulado más reciente.
        Assert.Empty(await ListadoAnteriorAsync(false));
        var fila = Assert.Single(await ListadoAnteriorAsync(true));
        Assert.Equal((b.EnvioCobroExpedienteId, "beto"), (fila.EnvioCobro.EnvioCobroExpedienteId, fila.EnvioCobro.UsuarioRetiro));

        // Después se puede volver a registrar por el contrato nuevo, con su propio seguimiento.
        Assert.True((await _cobros.RegistrarAsync(escenario.SentenciaId, escenario.ExpedienteId, Hoy, 30)).Value.Creado);
    }

    [FactConBase]
    public async Task Puts_simultaneos_con_datos_distintos_registran_uno_solo()
    {
        for (var vuelta = 0; vuelta < 5; vuelta++)
        {
            var escenario = await _cobros.CrearAsync($"simultaneo {vuelta}");
            var largada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tareas = Enumerable.Range(0, 6).Select(async i =>
            {
                await largada.Task;
                return await PutAsync(escenario.ExpedienteId, Hoy.AddDays(-(i % 2)));
            }).ToArray();
            largada.SetResult();

            var resultados = await Task.WhenAll(tareas).WaitAsync(TimeSpan.FromSeconds(30));

            var envios = await EnviosAsync(escenario.ExpedienteId);
            var registrado = Assert.Single(envios);
            Assert.All(resultados, x => Assert.True(
                x.IsSuccess
                    ? x.Value!.EnvioCobro!.EnvioCobroExpedienteId == registrado.Id
                    : x.Errors.Single() == ExpedienteErrors.EnvioCobroYaRegistrado
            ));
        }
    }

    private async Task<Result<ExpedienteResponse>> PutAsync(
        long expedienteId, DateOnly fecha, TipoDocumentoCobro tipo = TipoDocumentoCobro.Cedula, string? caratula = null)
    {
        await using var db = _base.CrearContexto();
        var actual = await db.Expedientes.AsNoTracking().Include(x => x.Casos).SingleAsync(x => x.ExpedienteId == expedienteId);
        return await Cobros.Expedientes(db, "editor").ActualizarAsync(expedienteId, new ActualizarExpedienteRequest
        {
            CasoIds = actual.Casos.Select(x => x.CasoId).ToArray(),
            TipoExpediente = actual.TipoExpediente,
            Caratula = caratula is null ? actual.Caratula : $"{actual.Caratula} {caratula}",
            EnvioCobro = new RegistrarEnvioCobroRequest { TipoDocumento = tipo, FechaEnvio = fecha },
        });
    }

    private async Task VincularCasoAsync(long expedienteId, string nombre, bool sentencia)
    {
        var caso = new Caso
        {
            Titulo = $"{_cobros.Marca} {nombre}", FaseInterna = "PRUEBA", FechaCreacion = DateTime.UtcNow, Activo = true,
            TipoExpedienteAdministrativoId = sentencia ? await _cobros.TipoSentenciaIdAsync() : null,
        };
        await using var db = _base.CrearContexto();
        db.Add(new CasoExpediente { Caso = caso, ExpedienteId = expedienteId });
        await db.SaveChangesAsync();
    }

    private async Task<string> CaratulaAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        return await db.Expedientes.Where(x => x.ExpedienteId == expedienteId).Select(x => x.Caratula).SingleAsync();
    }

    private async Task<IReadOnlyCollection<EnvioCobroResponse>> ListarDeAdministrativoAsync(long casoId)
    {
        await using var db = _base.CrearContexto();
        return (await Cobros.Servicio(db, "consulta").ListarEnviosDeAdministrativoAsync(casoId)).Value!;
    }

    private async Task<IReadOnlyCollection<ExpedienteCobroResponse>> ListadoAnteriorAsync(bool incluirRetirados)
    {
        await using var db = _base.CrearContexto();
        var pagina = await Cobros.Expedientes(db, "consulta").BuscarCobroAsync(new BuscarExpedientesCobroRequest
        {
            Busqueda = _cobros.Marca, IncluirRetirados = incluirRetirados, PageSize = 100,
        });
        Assert.Equal(pagina.Items.Count, pagina.TotalItems);
        return pagina.Items;
    }

    private async Task<(long Id, DateTime? Retiro, DateTime? Anulacion, DateTime? Modificacion)[]> EnviosAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        return (await db.EnviosCobroExpedientes.AsNoTracking().Where(x => x.ExpedienteId == expedienteId)
            .OrderBy(x => x.EnvioCobroExpedienteId).ToListAsync())
            .Select(x => (x.EnvioCobroExpedienteId, x.FechaRetiro, x.FechaAnulacion, x.FechaModificacion)).ToArray();
    }
}
