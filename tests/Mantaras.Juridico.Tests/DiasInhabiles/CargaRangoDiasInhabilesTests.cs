using System.Data.Common;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.DiasInhabiles;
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

namespace Mantaras.Juridico.Tests.DiasInhabiles;

public sealed class CrearRangoDiasInhabilesRequestValidatorTests
{
    [Theory]
    [InlineData("2027-01-01", "2027-01-01", "Feria", null)]
    [InlineData("2028-01-01", "2028-12-31", "Año bisiesto completo", null)]
    [InlineData("9999-12-30", "9999-12-31", "Última fecha posible", null)]
    [InlineData(null, "2027-01-31", "Feria", "Ingresá una fecha desde válida.")]
    [InlineData("0001-01-01", "2027-01-31", "Feria", "Ingresá una fecha desde válida.")]
    [InlineData("2027-01-01", null, "Feria", "Ingresá una fecha hasta válida.")]
    [InlineData("2027-01-02", "2027-01-01", "Feria", "La fecha desde no puede ser posterior a la fecha hasta.")]
    [InlineData("2027-01-01", "2028-01-02", "Feria", "El rango no puede superar los 366 días, contando ambas fechas.")]
    [InlineData("0202-01-01", "2027-01-31", "Feria", "El rango no puede superar los 366 días, contando ambas fechas.")]
    [InlineData("2027-01-01", "2027-01-31", null, "La descripción es obligatoria.")]
    [InlineData("2027-01-01", "2027-01-31", "   ", "La descripción es obligatoria.")]
    public void Valida_fechas_y_descripcion(
        string? desde,
        string? hasta,
        string? descripcion,
        string? error
    )
    {
        var resultado = new CrearRangoDiasInhabilesRequestValidator().Validate(
            new CrearRangoDiasInhabilesRequest
            {
                FechaDesde = desde is null ? null : DateOnly.Parse(desde),
                FechaHasta = hasta is null ? null : DateOnly.Parse(hasta),
                Descripcion = descripcion,
            }
        );

        Assert.Equal(
            error is null ? Array.Empty<string>() : new[] { error },
            resultado.Errors.Select(x => x.ErrorMessage)
        );
    }

    [Theory]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void El_largo_de_la_descripcion_no_cuenta_los_espacios_de_los_extremos(
        int largo,
        bool valida
    )
    {
        var resultado = new CrearRangoDiasInhabilesRequestValidator().Validate(
            new CrearRangoDiasInhabilesRequest
            {
                FechaDesde = new DateOnly(2027, 1, 1),
                FechaHasta = new DateOnly(2027, 1, 31),
                Descripcion = $"  {new string('a', largo)}  ",
            }
        );

        Assert.Equal(valida, resultado.IsValid);
    }
}

[Collection(ColeccionBaseAislada.Nombre)]
public sealed class CargaRangoDiasInhabilesTests : IAsyncLifetime
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(20);

    private readonly BaseAislada _base;
    private readonly List<JuridicoDbContext> _contextos = new();

    public CargaRangoDiasInhabilesTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

    public Task InitializeAsync() =>
        BaseAislada.CadenaConexion is null ? Task.CompletedTask : _base.VaciarAsync();

    public async Task DisposeAsync()
    {
        foreach (var contexto in _contextos)
        {
            await contexto.DisposeAsync();
        }

        if (BaseAislada.CadenaConexion is not null)
        {
            await _base.VaciarAsync();
        }
    }

    [FactConBase]
    public async Task Crea_todos_los_dias_entre_meses_incluidos_extremos_y_fines_de_semana()
    {
        // 2028 es bisiesto: incluye el 29 de febrero.
        var desde = new DateOnly(2028, 1, 30);
        var resumen = await Cargar(desde, new DateOnly(2028, 3, 2), "  Feria judicial  ");

        VerificarResumen(resumen, total: 33, agregados: 33, activos: 0, inactivos: 0);

        var dias = await LeerDiasAsync();
        Assert.Equal(Enumerable.Range(0, 33).Select(desde.AddDays), dias.Select(x => x.Fecha));
        Assert.Contains(dias, x => x.Fecha == new DateOnly(2028, 2, 29));
        Assert.Contains(dias, x => x.Fecha.DayOfWeek == DayOfWeek.Saturday);
        Assert.Contains(dias, x => x.Fecha.DayOfWeek == DayOfWeek.Sunday);
        Assert.All(dias, x =>
        {
            Assert.Equal("Feria judicial", x.Descripcion);
            Assert.Equal(OrigenDiaInhabil.Manual, x.Origen);
            Assert.True(x.Activo);
            Assert.False(x.ModificadoManualmente);
            Assert.Null(x.Fuente);
            Assert.Null(x.FechaFuente);
            Assert.Null(x.FechaSincronizacion);
            Assert.Equal("pruebas-rango", x.UsuarioCreacion);
            Assert.Null(x.FechaModificacion);
        });
    }

    [FactConBase]
    public async Task Crea_un_rango_que_cruza_de_anio_sin_marcar_el_calendario_como_importado()
    {
        var resumen = await Cargar(new DateOnly(2026, 12, 26), new DateOnly(2027, 1, 31));

        VerificarResumen(resumen, total: 37, agregados: 37, activos: 0, inactivos: 0);

        var dias = await LeerDiasAsync();
        Assert.Equal(6, dias.Count(x => x.Fecha.Year == 2026));
        Assert.Equal(31, dias.Count(x => x.Fecha.Year == 2027));

        await using var contexto = _base.CrearContexto();
        Assert.Empty(await contexto.CalendariosFeriadosImportados.ToListAsync());
    }

    [FactConBase]
    public async Task Admite_un_solo_dia_y_la_ultima_fecha_posible()
    {
        VerificarResumen(
            await Cargar(new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 2)),
            total: 1, agregados: 1, activos: 0, inactivos: 0
        );
        VerificarResumen(
            await Cargar(new DateOnly(9999, 12, 30), DateOnly.MaxValue),
            total: 2, agregados: 2, activos: 0, inactivos: 0
        );
    }

    [FactConBase]
    public async Task No_modifica_existentes_manuales_ni_importados_y_separa_los_inactivos()
    {
        await AgregarAsync(
            Importado(new DateOnly(2027, 1, 1), activo: true),
            Manual(new DateOnly(2027, 1, 4), activo: true),
            Manual(new DateOnly(2027, 1, 5), activo: false),
            Importado(new DateOnly(2027, 1, 6), activo: false),
            // Fuera del rango por un día: no se informan.
            Manual(new DateOnly(2026, 12, 31), activo: true),
            Manual(new DateOnly(2027, 1, 11), activo: false)
        );
        var antes = await LeerDiasAsync();

        var resumen = await Cargar(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 10));

        VerificarResumen(resumen, total: 10, agregados: 6, activos: 2, inactivos: 2);
        Assert.Equal(
            new[]
            {
                (new DateOnly(2027, 1, 1), true, OrigenDiaInhabil.FeriadoNacional, MotivoOmisionDiaInhabil.YaExiste),
                (new DateOnly(2027, 1, 4), true, OrigenDiaInhabil.Manual, MotivoOmisionDiaInhabil.YaExiste),
                (new DateOnly(2027, 1, 5), false, OrigenDiaInhabil.Manual, MotivoOmisionDiaInhabil.Inactivo),
                (new DateOnly(2027, 1, 6), false, OrigenDiaInhabil.FeriadoNacional, MotivoOmisionDiaInhabil.Inactivo),
            },
            resumen.Omitidos.Select(x => (x.Fecha, x.Activo, x.Origen, x.Motivo))
        );
        Assert.All(resumen.Omitidos, x =>
        {
            var original = antes.Single(a => a.DiaInhabilId == x.DiaInhabilId);
            Assert.Equal((original.Fecha, original.Descripcion), (x.Fecha, x.Descripcion));
        });

        var ids = antes.Select(x => x.DiaInhabilId).ToHashSet();
        var despues = await LeerDiasAsync();
        Assert.Equal(12, despues.Count);
        Assert.Equal(
            antes.Select(Instantanea),
            despues.Where(x => ids.Contains(x.DiaInhabilId)).Select(Instantanea)
        );
    }

    [FactConBase]
    public async Task Repetir_la_solicitud_no_crea_ni_modifica_registros()
    {
        var desde = new DateOnly(2027, 1, 1);
        var hasta = new DateOnly(2027, 1, 31);
        await Cargar(desde, hasta);
        var antes = await LeerDiasAsync();

        var repetida = await Cargar(desde, hasta, "Otra descripción");

        VerificarResumen(repetida, total: 31, agregados: 0, activos: 31, inactivos: 0);
        Assert.Equal(antes.Select(Instantanea), (await LeerDiasAsync()).Select(Instantanea));

        // Un rango superpuesto completa solo lo que falta.
        VerificarResumen(
            await Cargar(new DateOnly(2027, 1, 25), new DateOnly(2027, 2, 3)),
            total: 10, agregados: 3, activos: 7, inactivos: 0
        );
    }

    [FactConBase]
    public async Task Solicitudes_simultaneas_iguales_y_superpuestas_no_duplican()
    {
        var iguales = Enumerable.Range(0, 5)
            .Select(_ => (Desde: new DateOnly(2027, 1, 1), Hasta: new DateOnly(2027, 1, 31)));
        var superpuestas = Enumerable.Range(1, 5)
            .Select(i => (Desde: new DateOnly(2027, 1, 1).AddDays(i * 5), Hasta: new DateOnly(2027, 1, 31).AddDays(i * 5)));

        var resumenes = await Task.WhenAll(
            iguales.Concat(superpuestas).Select(x => Task.Run(() => Cargar(x.Desde, x.Hasta)))
        ).WaitAsync(Espera);

        // Del 1/1 al 25/2.
        var dias = await LeerDiasAsync();
        Assert.Equal(56, dias.Count);
        Assert.Equal(56, dias.Select(x => x.Fecha).Distinct().Count());
        Assert.Equal(56, resumenes.Sum(x => x.Agregados));
        Assert.All(resumenes, x => Assert.Equal(31, x.Agregados + x.OmitidosActivos));
    }

    [FactConBase]
    public async Task Espera_un_alta_en_curso_y_la_informa_como_omitida()
    {
        var fecha = new DateOnly(2027, 1, 15);
        await using var otro = _base.CrearContexto();
        await using var transaccion = await otro.Database.BeginTransactionAsync();
        otro.DiasInhabiles.Add(Manual(fecha, activo: true));
        await otro.SaveChangesAsync();

        var carga = Task.Run(() => Cargar(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)));
        await EsperarBloqueoAsync();
        Assert.False(carga.IsCompleted);

        await transaccion.CommitAsync();
        var resumen = await carga.WaitAsync(Espera);

        VerificarResumen(resumen, total: 31, agregados: 30, activos: 1, inactivos: 0);
        Assert.Equal(fecha, Assert.Single(resumen.Omitidos).Fecha);
        Assert.Equal("Manual existente", (await LeerDiasAsync()).Single(x => x.Fecha == fecha).Descripcion);
    }

    [FactConBase]
    public async Task Espera_una_baja_en_curso_y_la_informa_como_inactiva()
    {
        var fecha = new DateOnly(2027, 1, 15);
        await AgregarAsync(Manual(fecha, activo: true));
        await using var otro = _base.CrearContexto();
        await using var transaccion = await otro.Database.BeginTransactionAsync();
        (await otro.DiasInhabiles.SingleAsync()).Activo = false;
        await otro.SaveChangesAsync();

        var carga = Task.Run(() => Cargar(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)));
        await EsperarBloqueoAsync();
        await transaccion.CommitAsync();

        VerificarResumen(
            await carga.WaitAsync(Espera),
            total: 31, agregados: 30, activos: 0, inactivos: 1
        );
        Assert.False((await LeerDiasAsync()).Single(x => x.Fecha == fecha).Activo);
    }

    [FactConBase]
    public async Task Un_alta_individual_durante_la_carga_espera_y_responde_fecha_duplicada()
    {
        var fecha = new DateOnly(2027, 1, 15);
        var repositorio = new DiaInhabilRepository(NuevoContexto());
        await using var transaccion = await repositorio.IniciarCargaExclusivaAsync();
        await repositorio.AgregarAsync(Manual(fecha, activo: true));
        await repositorio.GuardarCambiosAsync();

        var alta = Task.Run(() => CrearServicio().CrearAsync(
            new GuardarDiaInhabilRequest { Fecha = fecha, Descripcion = "Alta individual" }
        ));
        await EsperarBloqueoAsync();

        // Las lecturas no esperan y todavía no ven la carga.
        Assert.Empty(await LeerDiasAsync().WaitAsync(Espera));

        await transaccion.ConfirmarAsync();
        var resultado = await alta.WaitAsync(Espera);

        Assert.Equal(DiaInhabilErrors.FechaDuplicada, Assert.Single(resultado.Errors));
        Assert.Single(await LeerDiasAsync());
    }

    [FactConBase]
    public async Task Un_error_en_una_fecha_revierte_todo_el_rango_y_permite_reintentar()
    {
        await AgregarAsync(Manual(new DateOnly(2027, 1, 3), activo: false));
        var antes = await LeerDiasAsync();
        await EjecutarSqlAsync(
            "ALTER TABLE \"DiasInhabiles\" ADD CONSTRAINT \"CK_PruebaRango\" CHECK (\"Fecha\" <> DATE '2027-01-20');"
        );

        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(
                () => Cargar(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31))
            );
            Assert.Equal(antes.Select(Instantanea), (await LeerDiasAsync()).Select(Instantanea));
        }
        finally
        {
            await EjecutarSqlAsync("ALTER TABLE \"DiasInhabiles\" DROP CONSTRAINT \"CK_PruebaRango\";");
        }

        // El bloqueo se liberó con el rollback.
        VerificarResumen(
            await Cargar(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)).WaitAsync(Espera),
            total: 31, agregados: 30, activos: 0, inactivos: 1
        );
    }

    [FactConBase]
    public async Task Un_error_despues_de_guardar_y_antes_de_confirmar_revierte_todo()
    {
        var interceptor = new FallaAlConfirmar();
        await using var contexto = new JuridicoDbContext(
            new DbContextOptionsBuilder<JuridicoDbContext>()
                .UseNpgsql(BaseAislada.CadenaConexion!)
                .AddInterceptors(interceptor)
                .Options
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() => CrearServicio(contexto)
            .CrearRangoAsync(Request(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31))));

        // Las 31 filas estaban escritas dentro de la transacción.
        Assert.Equal(31, interceptor.FilasAntesDeConfirmar);
        Assert.Empty(await LeerDiasAsync());
    }

    [FactConBase]
    public async Task Una_solicitud_invalida_no_escribe()
    {
        var resultado = await CrearServicio().CrearRangoAsync(
            Request(new DateOnly(2027, 1, 31), new DateOnly(2027, 1, 1))
        );

        Assert.Equal("DiasInhabiles.DatosInvalidos", Assert.Single(resultado.Errors).Code);
        Assert.Empty(await LeerDiasAsync());
    }

    [FactConBase]
    public async Task No_recalcula_vencimientos_anteriores_y_los_nuevos_saltean_la_feria()
    {
        var reglaId = await CrearReglaAsync();

        // Hábiles desde el jueves 31/12/2026: 1, 4, 5, 6, 7 de enero.
        var anterior = await AplicarAsync(reglaId);
        Assert.Equal(new DateOnly(2027, 1, 7), anterior.FechaCalculada);

        await Cargar(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));

        await using (var contexto = _base.CrearContexto())
        {
            var generacion = await contexto.AgendaGeneracionesReglas
                .Include(x => x.EntradaAgenda)
                .SingleAsync(x => x.AgendaGeneracionReglaId == anterior.AgendaGeneracionReglaId);
            Assert.Equal(new DateOnly(2027, 1, 7), generacion.EntradaAgenda.FechaVencimiento);
            Assert.Null(generacion.EntradaAgenda.FechaModificacion);
        }

        // Los fines de semana cargados no se descuentan dos veces: 1 a 5 de febrero.
        Assert.Equal(new DateOnly(2027, 2, 5), (await AplicarAsync(reglaId)).FechaCalculada);
    }

    private async Task<Application.Features.Agenda.Responses.AplicacionReglaVencimientoResponse> AplicarAsync(
        long reglaId
    )
    {
        var resultado = await new ReglasVencimientoService(
            new AgendaRepository(NuevoContexto()),
            new UsuarioFalso()
        ).AplicarAsync(reglaId, new AplicarReglaVencimientoRequest
        {
            FechaBase = new DateOnly(2026, 12, 31),
            OrigenFechaBase = OrigenFechaBaseAgenda.Manual,
            ClaveIdempotencia = Guid.NewGuid().ToString("N"),
        });

        Assert.True(resultado.IsSuccess, string.Join(" ", resultado.Errors.Select(x => x.Code)));
        return resultado.Value!;
    }

    private async Task<long> CrearReglaAsync()
    {
        await using var contexto = _base.CrearContexto();
        var nombre = $"PRUEBA RANGO {Guid.NewGuid():N}";
        var regla = new ReglaVencimiento
        {
            Nombre = nombre,
            CantidadDias = 5,
            TipoComputo = TipoComputoPlazo.DiasHabiles,
            FechaCreacion = DateTime.UtcNow,
            TipoEntrada = new TipoEntradaAgenda { Nombre = nombre, FechaCreacion = DateTime.UtcNow },
        };
        contexto.ReglasVencimiento.Add(regla);
        await contexto.SaveChangesAsync();
        return regla.ReglaVencimientoId;
    }

    // Espera hasta que otra sesión quede frenada por un bloqueo sobre la tabla.
    private async Task EsperarBloqueoAsync()
    {
        await using var contexto = _base.CrearContexto();
        var limite = DateTime.UtcNow + Espera;

        while (DateTime.UtcNow < limite)
        {
            var enEspera = await contexto.Database
                .SqlQueryRaw<int>(
                    "SELECT count(*)::int AS \"Value\" FROM pg_locks "
                    + "WHERE NOT granted AND relation = '\"DiasInhabiles\"'::regclass"
                )
                .SingleAsync();

            if (enEspera > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("Ninguna sesión quedó esperando el bloqueo de DiasInhabiles.");
    }

    private async Task<CargaRangoDiasInhabilesResponse> Cargar(
        DateOnly desde,
        DateOnly hasta,
        string descripcion = "Feria judicial"
    )
    {
        // Contexto propio: también se usa desde tareas simultáneas.
        await using var contexto = _base.CrearContexto();
        var resultado = await CrearServicio(contexto)
            .CrearRangoAsync(Request(desde, hasta, descripcion));

        Assert.True(resultado.IsSuccess, string.Join(" ", resultado.Errors.Select(x => x.Message)));
        Assert.Equal((desde, hasta), (resultado.Value!.FechaDesde, resultado.Value.FechaHasta));
        return resultado.Value;
    }

    private static void VerificarResumen(
        CargaRangoDiasInhabilesResponse resumen,
        int total,
        int agregados,
        int activos,
        int inactivos
    )
    {
        Assert.Equal(
            (total, agregados, activos, inactivos),
            (resumen.TotalDias, resumen.Agregados, resumen.OmitidosActivos, resumen.OmitidosInactivos)
        );
        Assert.Equal(total, agregados + activos + inactivos);
        Assert.Equal(activos + inactivos, resumen.Omitidos.Count);
    }

    private static CrearRangoDiasInhabilesRequest Request(
        DateOnly desde,
        DateOnly hasta,
        string descripcion = "Feria judicial"
    ) => new() { FechaDesde = desde, FechaHasta = hasta, Descripcion = descripcion };

    private static DiaInhabil Manual(DateOnly fecha, bool activo) => new()
    {
        Fecha = fecha,
        Descripcion = "Manual existente",
        Activo = activo,
        FechaCreacion = DateTime.UtcNow,
        UsuarioCreacion = "original",
    };

    private static DiaInhabil Importado(DateOnly fecha, bool activo) => new()
    {
        Fecha = fecha,
        Descripcion = "Feriado importado",
        Activo = activo,
        Origen = OrigenDiaInhabil.FeriadoNacional,
        Fuente = "argentina.gob.ar",
        FechaFuente = fecha,
        FechaSincronizacion = DateTime.UtcNow,
        ModificadoManualmente = !activo,
        FechaCreacion = DateTime.UtcNow,
        UsuarioCreacion = "original",
    };

    private static object Instantanea(DiaInhabil x) => (
        (x.DiaInhabilId, x.Fecha, x.Descripcion, x.Activo, x.Origen, x.Fuente),
        (x.FechaFuente, x.FechaSincronizacion, x.ModificadoManualmente),
        (x.FechaCreacion, x.UsuarioCreacion, x.FechaModificacion, x.UsuarioModificacion)
    );

    private async Task AgregarAsync(params DiaInhabil[] dias)
    {
        await using var contexto = _base.CrearContexto();
        contexto.DiasInhabiles.AddRange(dias);
        await contexto.SaveChangesAsync();
    }

    private async Task EjecutarSqlAsync(string sql)
    {
        await using var contexto = _base.CrearContexto();
        await contexto.Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<List<DiaInhabil>> LeerDiasAsync()
    {
        await using var contexto = _base.CrearContexto();
        return await contexto.DiasInhabiles.AsNoTracking().OrderBy(x => x.Fecha).ToListAsync();
    }

    private JuridicoDbContext NuevoContexto()
    {
        var contexto = _base.CrearContexto();
        _contextos.Add(contexto);
        return contexto;
    }

    private DiasInhabilesService CrearServicio(JuridicoDbContext? contexto = null) => new(
        new DiaInhabilRepository(contexto ?? NuevoContexto()),
        new UsuarioFalso(),
        new GuardarDiaInhabilRequestValidator(),
        new BuscarDiasInhabilesRequestValidator(),
        new CrearRangoDiasInhabilesRequestValidator()
    );

    private sealed class FallaAlConfirmar : DbTransactionInterceptor
    {
        public int FilasAntesDeConfirmar { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            FilasAntesDeConfirmar = await eventData.Context!.Set<DiaInhabil>()
                .CountAsync(cancellationToken);
            throw new InvalidOperationException("Falla simulada al confirmar.");
        }
    }

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "pruebas-rango";
    }
}
