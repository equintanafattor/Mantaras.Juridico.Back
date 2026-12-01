using System.Data.Common;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.DiasInhabiles;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Importacion;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Requests;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Responses;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Services;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Validators;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit.Abstractions;

namespace Mantaras.Juridico.Tests.DiasInhabiles;

// Carga por rango e importación de feriados al mismo tiempo, con los servicios
// y los bloqueos reales. Solo la fuente externa es un archivo de prueba.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class RangoConImportacionSimultaneaTests : IAsyncLifetime
{
    private const string Feria = "Feria judicial";

    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(20);
    private static readonly DateOnly TuristicoMarzo = new(2026, 3, 23);

    private readonly BaseAislada _base;
    private readonly ITestOutputHelper _salida;

    public RangoConImportacionSimultaneaTests(BaseAislada baseAislada, ITestOutputHelper salida)
    {
        _base = baseAislada;
        _salida = salida;
    }

    public Task InitializeAsync() => VaciarAsync();

    public Task DisposeAsync() => VaciarAsync();

    [FactConBase]
    public async Task Importacion_primero_el_rango_espera_y_conserva_los_feriados_importados()
    {
        await AgregarAsync(Existentes());
        var antes = await LeerDiasAsync();
        var vista = await VistaPreviaAsync();
        var pausa = new PausaAlConfirmar();

        var importacion = Task.Run(() => ImportarAsync(vista.Huella, pausa, TuristicoMarzo));
        await pausa.Alcanzada.WaitAsync(Espera);
        var rango = Task.Run(() => CargarAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        await EsperarBloqueoAsync("ShareRowExclusiveLock");
        Assert.False(rango.IsCompleted);

        pausa.Continuar();
        var confirmacion = await importacion.WaitAsync(Espera);
        var resumen = await rango.WaitAsync(Espera);

        Assert.True(confirmacion.IsSuccess);
        Assert.Equal(vista.Resumen.Nuevos + 1, confirmacion.Value!.Creados);

        var dias = await LeerDiasAsync();
        VerificarExistentesIntactos(antes, dias);
        VerificarSinDuplicados(dias, 365);

        var importados = Nuevos(antes, dias)
            .Where(x => x.Origen == OrigenDiaInhabil.FeriadoNacional)
            .ToArray();
        Assert.Equal(confirmacion.Value.Creados, importados.Length);
        Assert.Contains(importados, x => x.Fecha == TuristicoMarzo);
        Assert.All(importados, x =>
        {
            Assert.NotEqual(Feria, x.Descripcion);
            Assert.Null(x.FechaModificacion);
        });
        // El resumen del rango incluye lo que la importación confirmó mientras esperaba.
        Assert.All(importados, x => Assert.Contains(
            resumen.Omitidos,
            o => o.DiaInhabilId == x.DiaInhabilId && o.Motivo == MotivoOmisionDiaInhabil.YaExiste
        ));
        Assert.Equal(365 - antes.Count - importados.Length, resumen.Agregados);
        Assert.Equal(antes.Count(x => !x.Activo), resumen.OmitidosInactivos);
    }

    [FactConBase]
    public async Task Rango_primero_la_importacion_espera_y_se_rechaza_entera()
    {
        await AgregarAsync(Existentes());
        var antes = await LeerDiasAsync();
        var vista = await VistaPreviaAsync();
        var pausa = new PausaAlConfirmar();

        // Solo se superpone con una parte de los feriados a crear (los de junio).
        var rango = Task.Run(() => CargarAsync(
            new DateOnly(2026, 6, 1), new DateOnly(2026, 8, 31), pausa
        ));
        await pausa.Alcanzada.WaitAsync(Espera);
        var importacion = Task.Run(() => ImportarAsync(vista.Huella));
        await EsperarBloqueoAsync("RowExclusiveLock");
        Assert.False(importacion.IsCompleted);

        pausa.Continuar();
        var resumen = await rango.WaitAsync(Espera);
        var rechazada = await importacion.WaitAsync(Espera);

        Assert.Equal(DiaInhabilErrors.VistaPreviaDesactualizada, Assert.Single(rechazada.Errors));
        var trasRango = await LeerDiasAsync();
        VerificarExistentesIntactos(antes, trasRango);
        VerificarSinDuplicados(trasRango, antes.Count + resumen.Agregados);
        // Tampoco quedan los feriados que no se superponen ni el calendario.
        Assert.All(
            Nuevos(antes, trasRango),
            x => Assert.Equal((OrigenDiaInhabil.Manual, Feria), (x.Origen, x.Descripcion))
        );
        Assert.False(await HayCalendarioAsync());

        // Con una vista previa nueva se importa el resto, sin pisar la feria.
        var nueva = await VistaPreviaAsync();
        Assert.True(nueva.Resumen.Nuevos < vista.Resumen.Nuevos);
        var confirmacion = await ImportarAsync(nueva.Huella);
        Assert.True(confirmacion.IsSuccess);
        Assert.Equal(nueva.Resumen.Nuevos, confirmacion.Value!.Creados);

        var dias = await LeerDiasAsync();
        VerificarExistentesIntactos(trasRango, dias);
        VerificarSinDuplicados(dias, trasRango.Count + nueva.Resumen.Nuevos);
    }

    [FactConBase]
    public async Task Rango_primero_si_los_feriados_superpuestos_ya_existian_la_importacion_se_aplica()
    {
        await AgregarAsync(Existentes());
        var antes = await LeerDiasAsync();
        var vista = await VistaPreviaAsync();
        var pausa = new PausaAlConfirmar();

        // Los feriados nacionales de julio y agosto ya tienen registro: ninguna
        // de las dos operaciones los crea, así que no chocan. El rango sí crea el
        // 10/7, que la importación solo ofrece para revisar y acá no se incluye.
        var rango = Task.Run(() => CargarAsync(
            new DateOnly(2026, 7, 1), new DateOnly(2026, 8, 31), pausa
        ));
        await pausa.Alcanzada.WaitAsync(Espera);
        var importacion = Task.Run(() => ImportarAsync(vista.Huella));
        await EsperarBloqueoAsync("RowExclusiveLock");
        pausa.Continuar();

        Assert.Equal(58, (await rango.WaitAsync(Espera)).Agregados);
        var confirmacion = await importacion.WaitAsync(Espera);
        Assert.True(confirmacion.IsSuccess);
        Assert.Equal(vista.Resumen.Nuevos, confirmacion.Value!.Creados);

        var dias = await LeerDiasAsync();
        VerificarExistentesIntactos(antes, dias);
        VerificarSinDuplicados(dias, antes.Count + 58 + vista.Resumen.Nuevos);
        Assert.Contains(vista.RequierenRevision, x => x.Fecha == new DateOnly(2026, 7, 10));
        Assert.Equal(
            (OrigenDiaInhabil.Manual, Feria),
            dias.Where(x => x.Fecha == new DateOnly(2026, 7, 10))
                .Select(x => (x.Origen, x.Descripcion))
                .Single()
        );
    }

    [FactConBase]
    public async Task Rango_primero_sin_fechas_superpuestas_la_importacion_espera_y_se_aplica()
    {
        var vista = await VistaPreviaAsync();
        var pausa = new PausaAlConfirmar();

        // En septiembre de 2026 no hay feriados nacionales.
        var rango = Task.Run(() => CargarAsync(
            new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), pausa
        ));
        await pausa.Alcanzada.WaitAsync(Espera);
        var importacion = Task.Run(() => ImportarAsync(vista.Huella));
        await EsperarBloqueoAsync("RowExclusiveLock");
        pausa.Continuar();

        Assert.Equal(30, (await rango.WaitAsync(Espera)).Agregados);
        var confirmacion = await importacion.WaitAsync(Espera);
        Assert.True(confirmacion.IsSuccess);
        Assert.Equal(17, confirmacion.Value!.Creados);
        VerificarSinDuplicados(await LeerDiasAsync(), 47);
    }

    [FactConBase]
    public async Task Carreras_sin_pausas_no_duplican_ni_sobrescriben()
    {
        var aplicadas = 0;
        var rechazadas = 0;

        for (var vuelta = 0; vuelta < 40; vuelta++)
        {
            await VaciarAsync();
            await AgregarAsync(Existentes());
            var antes = await LeerDiasAsync();
            var vista = await VistaPreviaAsync();
            var largada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // Alterna qué operación sale primero, con distintas demoras.
            var demora = vuelta / 2 % 5 * 4;
            var demoraRango = vuelta % 2 == 0 ? demora : 0;
            var demoraImportacion = vuelta % 2 == 0 ? 0 : demora;

            async Task<T> Largar<T>(int milisegundos, Func<Task<T>> operacion)
            {
                await largada.Task;
                await Task.Delay(milisegundos);
                return await operacion();
            }

            var anual = Largar(demoraRango, () => CargarAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
            var invierno = Largar(demoraRango, () => CargarAsync(new DateOnly(2026, 6, 15), new DateOnly(2026, 8, 20)));
            var importacion = Largar(demoraImportacion, () => ImportarAsync(vista.Huella));
            largada.SetResult();

            // Un deadlock u otro error inesperado haría fallar la espera.
            await Task.WhenAll(anual, invierno, importacion).WaitAsync(Espera);

            var dias = await LeerDiasAsync();
            VerificarExistentesIntactos(antes, dias);
            VerificarSinDuplicados(dias, 365);

            var nuevos = Nuevos(antes, dias);
            var importados = nuevos.Count(x => x.Origen == OrigenDiaInhabil.FeriadoNacional);
            var manuales = nuevos.Where(x => x.Origen == OrigenDiaInhabil.Manual).ToArray();
            Assert.All(manuales, x => Assert.Equal(Feria, x.Descripcion));
            Assert.Equal((await anual).Agregados + (await invierno).Agregados, manuales.Length);

            var resultado = await importacion;

            if (resultado.IsSuccess)
            {
                aplicadas++;
                Assert.Equal(vista.Resumen.Nuevos, resultado.Value!.Creados);
                Assert.Equal(resultado.Value.Creados, importados);
                Assert.True(await HayCalendarioAsync());
            }
            else
            {
                rechazadas++;
                Assert.Equal(DiaInhabilErrors.VistaPreviaDesactualizada, Assert.Single(resultado.Errors));
                Assert.Equal(0, importados);
                Assert.False(await HayCalendarioAsync());
            }
        }

        _salida.WriteLine($"Importaciones aplicadas: {aplicadas}; rechazadas con VistaPreviaDesactualizada: {rechazadas}.");
        Assert.Equal(40, aplicadas + rechazadas);
    }

    // Cubre feriados y días comunes; manuales e importados; activos e inactivos.
    private static DiaInhabil[] Existentes() => new[]
    {
        Existente(new DateOnly(2026, 5, 1), OrigenDiaInhabil.Manual, activo: true),
        Existente(new DateOnly(2026, 7, 9), OrigenDiaInhabil.Manual, activo: false),
        Existente(new DateOnly(2026, 12, 25), OrigenDiaInhabil.FeriadoNacional, activo: true),
        Existente(new DateOnly(2026, 8, 17), OrigenDiaInhabil.FeriadoNacional, activo: false),
        Existente(new DateOnly(2026, 7, 15), OrigenDiaInhabil.Manual, activo: true),
        Existente(new DateOnly(2026, 7, 16), OrigenDiaInhabil.Manual, activo: false),
    };

    private static DiaInhabil Existente(DateOnly fecha, OrigenDiaInhabil origen, bool activo)
    {
        var importado = origen == OrigenDiaInhabil.FeriadoNacional;

        return new DiaInhabil
        {
            Fecha = fecha,
            Descripcion = "Registro anterior",
            Activo = activo,
            Origen = origen,
            Fuente = importado ? "argentina.gob.ar" : null,
            FechaFuente = importado ? fecha : null,
            FechaSincronizacion = importado ? DateTime.UtcNow : null,
            // Con cambios manuales: la importación no debe actualizarlo.
            ModificadoManualmente = importado,
            FechaCreacion = DateTime.UtcNow,
            UsuarioCreacion = "original",
        };
    }

    private static DiaInhabil[] Nuevos(
        IEnumerable<DiaInhabil> antes,
        IEnumerable<DiaInhabil> despues
    ) => despues.ExceptBy(antes.Select(x => x.DiaInhabilId), x => x.DiaInhabilId).ToArray();

    private static void VerificarExistentesIntactos(
        IReadOnlyCollection<DiaInhabil> antes,
        IReadOnlyCollection<DiaInhabil> despues
    )
    {
        var ids = antes.Select(x => x.DiaInhabilId).ToHashSet();
        Assert.Equal(
            antes.Select(Instantanea),
            despues.Where(x => ids.Contains(x.DiaInhabilId)).Select(Instantanea)
        );
    }

    private static void VerificarSinDuplicados(IReadOnlyCollection<DiaInhabil> dias, int cantidad)
    {
        Assert.Equal(cantidad, dias.Count);
        Assert.Equal(cantidad, dias.Select(x => x.Fecha).Distinct().Count());
    }

    private static object Instantanea(DiaInhabil x) => (
        (x.DiaInhabilId, x.Fecha, x.Descripcion, x.Activo, x.Origen, x.Fuente),
        (x.FechaFuente, x.FechaSincronizacion, x.ModificadoManualmente),
        (x.FechaCreacion, x.UsuarioCreacion, x.FechaModificacion, x.UsuarioModificacion)
    );

    private async Task<VistaPreviaImportacionFeriadosResponse> VistaPreviaAsync()
    {
        await using var contexto = _base.CrearContexto();
        return (await CrearImportacion(contexto).ObtenerVistaPreviaAsync(2026)).Value!;
    }

    private async Task<Result<ConfirmacionImportacionFeriadosResponse>> ImportarAsync(
        string huella,
        PausaAlConfirmar? pausa = null,
        params DateOnly[] revision
    )
    {
        await using var contexto = CrearContexto(pausa);
        return await CrearImportacion(contexto).ConfirmarAsync(
            2026,
            new ConfirmarImportacionFeriadosRequest
            {
                Huella = huella,
                FechasRevisionIncluidas = revision,
            }
        );
    }

    private async Task<CargaRangoDiasInhabilesResponse> CargarAsync(
        DateOnly desde,
        DateOnly hasta,
        PausaAlConfirmar? pausa = null
    )
    {
        await using var contexto = CrearContexto(pausa);
        var resultado = await new DiasInhabilesService(
            new DiaInhabilRepository(contexto),
            new UsuarioFalso(),
            new GuardarDiaInhabilRequestValidator(),
            new BuscarDiasInhabilesRequestValidator(),
            new CrearRangoDiasInhabilesRequestValidator()
        ).CrearRangoAsync(new CrearRangoDiasInhabilesRequest
        {
            FechaDesde = desde,
            FechaHasta = hasta,
            Descripcion = Feria,
        });

        Assert.True(resultado.IsSuccess, string.Join(" ", resultado.Errors.Select(x => x.Message)));
        Assert.Equal(
            resultado.Value!.TotalDias,
            resultado.Value.Agregados + resultado.Value.Omitidos.Count
        );
        return resultado.Value;
    }

    private JuridicoDbContext CrearContexto(PausaAlConfirmar? pausa)
    {
        var opciones = new DbContextOptionsBuilder<JuridicoDbContext>()
            .UseNpgsql(BaseAislada.CadenaConexion!);

        if (pausa is not null)
        {
            opciones.AddInterceptors(pausa);
        }

        return new JuridicoDbContext(opciones.Options);
    }

    private static ImportacionFeriadosService CrearImportacion(JuridicoDbContext contexto) => new(
        new DiaInhabilRepository(contexto),
        new FuenteFalsa(),
        new UsuarioFalso(),
        new ConfirmarImportacionFeriadosRequestValidator()
    );

    // Espera hasta que otra sesión quede frenada por el bloqueo indicado.
    private async Task EsperarBloqueoAsync(string modo)
    {
        await using var contexto = _base.CrearContexto();
        var limite = DateTime.UtcNow + Espera;

        while (DateTime.UtcNow < limite)
        {
            var enEspera = await contexto.Database
                .SqlQuery<int>(
                    $"""
                    SELECT count(*)::int AS "Value" FROM pg_locks
                    WHERE NOT granted AND mode = {modo}
                      AND relation = '"DiasInhabiles"'::regclass
                    """
                )
                .SingleAsync();

            if (enEspera > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Ninguna sesión quedó esperando {modo} sobre DiasInhabiles.");
    }

    private async Task AgregarAsync(DiaInhabil[] dias)
    {
        await using var contexto = _base.CrearContexto();
        contexto.DiasInhabiles.AddRange(dias);
        await contexto.SaveChangesAsync();
    }

    private async Task<List<DiaInhabil>> LeerDiasAsync()
    {
        await using var contexto = _base.CrearContexto();
        return await contexto.DiasInhabiles.AsNoTracking().OrderBy(x => x.Fecha).ToListAsync();
    }

    private async Task<bool> HayCalendarioAsync()
    {
        await using var contexto = _base.CrearContexto();
        return await contexto.CalendariosFeriadosImportados.AnyAsync();
    }

    private Task VaciarAsync() =>
        BaseAislada.CadenaConexion is null ? Task.CompletedTask : _base.VaciarAsync();

    // Deja la transacción abierta, con todo escrito, hasta que la prueba la libere.
    private sealed class PausaAlConfirmar : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource _alcanzada =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _continuar =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Alcanzada => _alcanzada.Task;

        public void Continuar() => _continuar.TrySetResult();

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            _alcanzada.TrySetResult();
            // Con límite: si la prueba falla antes, no deja el bloqueo tomado.
            await _continuar.Task.WaitAsync(Espera, cancellationToken);
            return result;
        }
    }

    private sealed class FuenteFalsa : IFuenteFeriadosNacionales
    {
        public string Codigo => "argentina.gob.ar";

        public string Nombre => "Fuente de prueba";

        public string ConstruirUrl(int anio) => $"https://fixture/{anio}";

        public Task<Result<PublicacionFeriadosNacionales>> ObtenerAsync(
            int anio,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(
            Result<PublicacionFeriadosNacionales>.Success(Fixtures.Publicacion(anio))
        );
    }

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "pruebas-rango-importacion";
    }
}
