using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Services;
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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Mantaras.Juridico.Tests.DiasInhabiles;

// Base con calendarios importados con argentina.gob.ar antes de esta versión: se migra
// y se vuelve a importar con ArgentinaDatos. Usa su propia base ("<MANTARAS_TEST_DB>_transicion"),
// que se recrea en cada corrida, porque necesita partir de la migración anterior.
public sealed class TransicionProveedorFeriadosTests : IAsyncLifetime
{
    private const string MigracionAnterior = "20261201212732_AgregarRetiroCobro";
    private const string UrlGob2026 = "https://www.argentina.gob.ar/sites/default/files/holidays-2026-es.json";

    private static readonly DateTime PublicacionGob2026 = new(2026, 10, 2, 12, 42, 31, DateTimeKind.Utc);
    private static readonly DateTime SincronizacionGob = new(2026, 11, 24, 22, 1, 13, DateTimeKind.Utc);

    private readonly FuenteArgentinaDatosFalsa _fuente = new();
    private string _cadena = null!;

    public async Task InitializeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        var builder = new NpgsqlConnectionStringBuilder(BaseAislada.CadenaConexion);
        builder.Database += "_transicion";
        _cadena = builder.ConnectionString;

        await using var db = CrearContexto();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(MigracionAnterior);
    }

    public async Task DisposeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await using var db = CrearContexto();
        await db.Database.EnsureDeletedAsync();
    }

    [FactConBase]
    public async Task Importar_con_ArgentinaDatos_conserva_lo_importado_con_el_proveedor_anterior()
    {
        // ---- Estado previo, tal como lo dejaba la versión con argentina.gob.ar ----
        await CargarImportacionAnteriorAsync();

        await using (var db = CrearContexto())
        {
            await db.Database.MigrateAsync();
        }

        var antes = await LeerDiasAsync();

        // La migración pasa el calendario existente al historial con su procedencia original.
        var estadoInicial = (await Servicio().ObtenerEstadoAsync(2026)).Value!;
        Assert.True(estadoInicial.CalendarioCargado);
        Assert.Equal(FuentesFeriados.ArgentinaGobAr, estadoInicial.Fuente!.Codigo);
        Assert.Equal(FuentesFeriados.Nombre(FuentesFeriados.ArgentinaGobAr), estadoInicial.Fuente.Nombre);
        var historialInicial = Assert.Single(estadoInicial.Sincronizaciones);
        Assert.Equal(
            (FuentesFeriados.ArgentinaGobAr, UrlGob2026, (DateTime?)PublicacionGob2026, SincronizacionGob, 18),
            (historialInicial.Fuente.Codigo, historialInicial.Fuente.Url, historialInicial.FechaPublicacionFuente, historialInicial.FechaSincronizacion, historialInicial.Creados)
        );

        // ---- Vista previa 2026 con ArgentinaDatos ----
        var vista = (await Servicio().ObtenerVistaPreviaAsync(2026)).Value!;
        Assert.Equal(FuentesFeriados.ArgentinaDatos, vista.Fuente.Codigo);
        Assert.Null(vista.FechaPublicacionFuente);
        Assert.Equal(FuentesFeriados.ArgentinaGobAr, vista.FuenteUltimaSincronizacion!.Codigo);
        // Mismas fechas con otra redacción: nada nuevo ni para actualizar.
        Assert.Equal((0, 0, 1), (vista.Resumen.Nuevos, vista.Resumen.Actualizables, vista.Resumen.Conflictos));
        Assert.Empty(vista.AusentesEnFuente);
        var anioNuevo = vista.Items.Single(x => x.Fecha == new DateOnly(2026, 1, 1));
        Assert.Equal((EstadoImportacionFeriado.Existente, "Año Nuevo"), (anioNuevo.Estado, anioNuevo.DescripcionExistente));
        Assert.Equal(EstadoImportacionFeriado.Conflicto, Estado(vista, 5, 25)); // inactivo
        Assert.Equal(EstadoImportacionFeriado.Existente, Estado(vista, 5, 1)); // modificado a mano
        // Puentes: a revisión. El 23/3 ya se había incluido con el proveedor anterior.
        Assert.Equal(
            new[] { (new DateOnly(2026, 3, 23), EstadoImportacionFeriado.Existente), (new DateOnly(2026, 7, 10), EstadoImportacionFeriado.Nuevo), (new DateOnly(2026, 12, 7), EstadoImportacionFeriado.Nuevo) },
            vista.RequierenRevision.Select(x => (x.Fecha, x.Estado))
        );

        var confirmacion = await ConfirmarAsync(2026, vista.Huella);
        Assert.False(confirmacion.YaAplicada);
        Assert.Equal((0, 0), (confirmacion.Creados, confirmacion.Actualizados));
        Assert.Equal(FuentesFeriados.ArgentinaDatos, confirmacion.Fuente.Codigo);

        // Reintento: misma respuesta, sin otra sincronización.
        Assert.True((await ConfirmarAsync(2026, vista.Huella)).YaAplicada);

        // Ningún registro cambió: ni fecha, descripción, estado, fuente ni sincronización.
        Assert.Equal(antes, await LeerDiasAsync());

        var estado = (await Servicio().ObtenerEstadoAsync(2026)).Value!;
        Assert.Equal(FuentesFeriados.ArgentinaDatos, estado.Fuente!.Codigo);
        Assert.Equal("https://fixture-ad/2026", estado.Fuente.Url);
        Assert.Null(estado.FechaPublicacionFuente);
        Assert.Equal(SincronizacionGob, estado.PrimeraSincronizacion);
        Assert.Equal(
            new[] { FuentesFeriados.ArgentinaDatos, FuentesFeriados.ArgentinaGobAr },
            estado.Sincronizaciones.Select(x => x.Fuente.Codigo)
        );
        Assert.Equal(PublicacionGob2026, estado.Sincronizaciones.Last().FechaPublicacionFuente);
        Assert.Null(estado.Sincronizaciones.First().FechaPublicacionFuente);

        // ---- 2025: ArgentinaDatos publica el Día de la Diversidad el domingo 12/10 y el
        // viernes 10/10 (feriado trasladado según argentina.gob.ar) como puente ----
        var vista2025 = (await Servicio().ObtenerVistaPreviaAsync(2025)).Value!;
        var diezDeOctubre = vista2025.RequierenRevision.Single(x => x.Fecha == new DateOnly(2025, 10, 10));
        Assert.Equal(EstadoImportacionFeriado.Existente, diezDeOctubre.Estado);
        Assert.Equal(EstadoImportacionFeriado.Nuevo, vista2025.Items.Single(x => x.Fecha == new DateOnly(2025, 10, 12)).Estado);
        Assert.Equal(1, vista2025.Resumen.Nuevos);
        Assert.Empty(vista2025.AusentesEnFuente);
        Assert.Equal(1, (await ConfirmarAsync(2025, vista2025.Huella)).Creados);

        var despues = await LeerDiasAsync();
        // Sin fechas duplicadas, sin borrados y con la procedencia original intacta.
        Assert.Equal(despues.Length, despues.Select(x => x.Fecha).Distinct().Count());
        Assert.Equal(antes, despues.Where(x => antes.Any(a => a.Id == x.Id)).ToArray());
        var nuevo = Assert.Single(despues.Where(x => antes.All(a => a.Id != x.Id)));
        Assert.Equal((new DateOnly(2025, 10, 12), FuentesFeriados.ArgentinaDatos, true), (nuevo.Fecha, nuevo.Fuente, nuevo.Activo));
        Assert.Equal(FuentesFeriados.ArgentinaGobAr, despues.Single(x => x.Fecha == new DateOnly(2025, 10, 10)).Fuente);
    }

    [FactConBase]
    public async Task Importar_un_anio_nuevo_no_recalcula_vencimientos_ya_generados()
    {
        await using (var db = CrearContexto())
        {
            await db.Database.MigrateAsync();
        }

        await CargarCalendarioAsync(2026);
        var reglaId = await CrearReglaAsync();

        // 10 días hábiles desde el 21/12/2026 cruzan a 2027, que no tiene calendario.
        var aplicada = await AplicarAsync(reglaId);
        Assert.Equal(2027, Assert.Single(aplicada.Advertencias).Anio);
        var generacionAntes = await LeerGeneracionAsync(aplicada.AgendaGeneracionReglaId);

        Assert.Equal(DiaInhabilErrors.AnioNoDisponible, (await Servicio().ObtenerVistaPreviaAsync(2028)).Errors.Single());

        var vista = (await Servicio().ObtenerVistaPreviaAsync(2027)).Value!;
        Assert.Equal(16, vista.Resumen.Nuevos);
        await ConfirmarAsync(2027, vista.Huella);

        // El año queda cubierto con ArgentinaDatos.
        var estado = (await Servicio().ObtenerEstadoAsync(2027)).Value!;
        Assert.True(estado.CalendarioCargado);
        Assert.Equal(FuentesFeriados.ArgentinaDatos, estado.Fuente!.Codigo);

        // Lo ya generado no cambia: ni fecha ni advertencia.
        Assert.Equal(generacionAntes, await LeerGeneracionAsync(aplicada.AgendaGeneracionReglaId));

        // Un cálculo nuevo ya usa 2027 importado y no advierte.
        var nueva = await AplicarAsync(reglaId);
        Assert.Empty(nueva.Advertencias);
    }

    private async Task CargarImportacionAnteriorAsync()
    {
        await using var db = CrearContexto();

        foreach (var anio in new[] { 2025, 2026 })
        {
            var plan = PlanificadorImportacionFeriados.Construir(Fixtures.Publicacion(anio), Array.Empty<DiaInhabil>());
            var importados = plan.FeriadosNacionales.ToList();

            if (anio == 2026)
            {
                // El usuario había incluido el turístico del 23/3 desde revisión.
                importados.Add(plan.RequierenRevision.Single(x => x.Fecha == new DateOnly(2026, 3, 23)));
            }

            foreach (var item in importados)
            {
                var dia = new DiaInhabil
                {
                    Fecha = item.Fecha, Descripcion = item.Descripcion, Origen = OrigenDiaInhabil.FeriadoNacional,
                    Fuente = FuentesFeriados.ArgentinaGobAr, FechaFuente = item.Fecha, FechaSincronizacion = SincronizacionGob,
                    Activo = true, FechaCreacion = SincronizacionGob, UsuarioCreacion = "anterior",
                };

                if (item.Fecha == new DateOnly(2026, 5, 1))
                {
                    dia.Descripcion = "Día del Trabajador (editado)";
                    dia.ModificadoManualmente = true;
                }
                else if (item.Fecha == new DateOnly(2026, 5, 25))
                {
                    dia.Activo = false;
                    dia.ModificadoManualmente = true;
                }

                db.DiasInhabiles.Add(dia);
            }

            db.CalendariosFeriadosImportados.Add(new CalendarioFeriadosImportado
            {
                Anio = anio, Fuente = FuentesFeriados.ArgentinaGobAr,
                UrlFuente = anio == 2026 ? UrlGob2026 : UrlGob2026.Replace("2026", "2025"),
                FechaPublicacionFuente = anio == 2026 ? PublicacionGob2026 : null,
                FechaPrimeraSincronizacion = SincronizacionGob, FechaSincronizacion = SincronizacionGob,
                UsuarioSincronizacion = "anterior", UltimaClaveConfirmacion = new string('a', 64),
                Creados = importados.Count,
            });
        }

        db.DiasInhabiles.Add(new DiaInhabil
        {
            Fecha = new DateOnly(2026, 1, 15), Descripcion = "Feria judicial", Origen = OrigenDiaInhabil.Manual,
            Activo = true, FechaCreacion = SincronizacionGob,
        });

        // Las tablas que se cargan acá no cambian con la migración nueva.
        await db.SaveChangesAsync();
    }

    private async Task CargarCalendarioAsync(int anio)
    {
        var vista = (await Servicio().ObtenerVistaPreviaAsync(anio)).Value!;
        await ConfirmarAsync(anio, vista.Huella);
    }

    private async Task<long> CrearReglaAsync()
    {
        await using var db = CrearContexto();
        var regla = new ReglaVencimiento
        {
            Nombre = "TRANSICION hábiles", CantidadDias = 10, TipoComputo = TipoComputoPlazo.DiasHabiles,
            FechaCreacion = DateTime.UtcNow,
            TipoEntrada = new TipoEntradaAgenda { Nombre = "TRANSICION", FechaCreacion = DateTime.UtcNow, Activo = true },
            Activo = true,
        };
        db.ReglasVencimiento.Add(regla);
        await db.SaveChangesAsync();
        return regla.ReglaVencimientoId;
    }

    private async Task<Application.Features.Agenda.Responses.AplicacionReglaVencimientoResponse> AplicarAsync(long reglaId)
    {
        await using var db = CrearContexto();
        var result = await new ReglasVencimientoService(new AgendaRepository(db), new UsuarioFalso())
            .AplicarAsync(reglaId, new AplicarReglaVencimientoRequest
            {
                FechaBase = new DateOnly(2026, 12, 21),
                OrigenFechaBase = OrigenFechaBaseAgenda.Manual,
                ClaveIdempotencia = Guid.NewGuid().ToString("N"),
            });
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return result.Value!;
    }

    private async Task<object> LeerGeneracionAsync(long generacionId)
    {
        await using var db = CrearContexto();
        var generacion = await db.AgendaGeneracionesReglas.AsNoTracking()
            .Include(x => x.EntradaAgenda)
            .SingleAsync(x => x.AgendaGeneracionReglaId == generacionId);
        return (
            generacion.FechaBase,
            string.Join(",", generacion.AniosSinCalendario),
            generacion.EntradaAgenda.FechaVencimiento,
            generacion.EntradaAgenda.FechaModificacion
        );
    }

    private async Task<ConfirmacionImportacionFeriadosResponse> ConfirmarAsync(int anio, string huella)
    {
        var result = await Servicio().ConfirmarAsync(anio, new ConfirmarImportacionFeriadosRequest { Huella = huella });
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return result.Value!;
    }

    private async Task<Dia[]> LeerDiasAsync()
    {
        await using var db = CrearContexto();
        return (await db.DiasInhabiles.AsNoTracking().OrderBy(x => x.DiaInhabilId).ToListAsync())
            .Select(x => new Dia(
                x.DiaInhabilId, x.Fecha, x.Descripcion, x.Activo, x.Origen, x.Fuente, x.FechaFuente,
                x.FechaSincronizacion, x.ModificadoManualmente, x.FechaModificacion
            ))
            .ToArray();
    }

    private static EstadoImportacionFeriado Estado(VistaPreviaImportacionFeriadosResponse vista, int mes, int dia) =>
        vista.Items.Single(x => x.Fecha == new DateOnly(2026, mes, dia)).Estado;

    private ImportacionFeriadosService Servicio() => new(
        new DiaInhabilRepository(CrearContexto()),
        _fuente,
        new UsuarioFalso(),
        new ConfirmarImportacionFeriadosRequestValidator()
    );

    private JuridicoDbContext CrearContexto() => new(
        new DbContextOptionsBuilder<JuridicoDbContext>().UseNpgsql(_cadena).Options
    );

    private sealed record Dia(
        long Id, DateOnly Fecha, string Descripcion, bool Activo, OrigenDiaInhabil Origen, string? Fuente,
        DateOnly? FechaFuente, DateTime? FechaSincronizacion, bool ModificadoManualmente, DateTime? FechaModificacion
    );

    // Respuestas reales de ArgentinaDatos; 2028 no está publicado (404 real).
    private sealed class FuenteArgentinaDatosFalsa : IFuenteFeriadosNacionales
    {
        public string Codigo => FuentesFeriados.ArgentinaDatos;

        public string Nombre => FuentesFeriados.Nombre(Codigo);

        public string ConstruirUrl(int anio) => $"https://fixture-ad/{anio}";

        public Task<Result<PublicacionFeriadosNacionales>> ObtenerAsync(
            int anio,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(
            anio is >= 2025 and <= 2027
                ? Result<PublicacionFeriadosNacionales>.Success(Fixtures.PublicacionArgentinaDatos(anio))
                : Result<PublicacionFeriadosNacionales>.Failure(DiaInhabilErrors.AnioNoDisponible)
        );
    }

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "transicion";
    }
}
