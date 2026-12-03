using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Casos.Services;
using Mantaras.Juridico.Application.Features.Expedientes;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.Expedientes;

// POST /api/casos/{casoId}/expedientes/{expedienteId} con servicios, transacciones y
// bloqueos reales. Cada operación usa su propio contexto, como cada solicitud de la API.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class VincularCasoExpedienteTests : IAsyncLifetime
{
    private readonly BaseAislada _base;
    private readonly string _marca = "VINCULO " + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    public VincularCasoExpedienteTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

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
        await db.CasosExpedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Expedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Casos.Where(x => x.Titulo.StartsWith(_marca)).ExecuteDeleteAsync();
    }

    [FactConBase]
    public async Task Agrega_el_vinculo_sin_tocar_los_otros_ni_los_datos_del_judicial()
    {
        var original = await CrearCasoAsync("original");
        var otro = await CrearCasoAsync("otro");
        var nuevo = await CrearCasoAsync("nuevo");
        var judicial = await CrearJudicialAsync("judicial", TipoExpediente.Incidente, original, otro);
        var antes = await LeerJudicialAsync(judicial);

        var result = await VincularAsync(nuevo, judicial);

        Assert.True(result.IsSuccess, Codigos(result));
        Assert.True(result.Value!.Creado);
        Assert.Equal((nuevo, judicial), (result.Value.CasoId, result.Value.ExpedienteId));
        Assert.Equal(
            new[] { original, otro, nuevo }.Order(),
            result.Value.Expediente.Casos.Select(x => x.CasoId).Order()
        );
        Assert.Equal(new[] { original, otro, nuevo }.Order(), await CasosDeAsync(judicial));
        // Datos y auditoría del judicial intactos.
        Assert.Equal(antes, await LeerJudicialAsync(judicial));

        // Visible desde ambas fichas.
        await using (var db = _base.CrearContexto())
        {
            var detalle = (await Expedientes(db).ObtenerPorIdAsync(judicial)).Value!;
            Assert.Contains(detalle.Casos, x => x.CasoId == nuevo);
        }

        await using (var db = _base.CrearContexto())
        {
            var caso = (await Casos(db).ObtenerPorIdAsync(nuevo)).Value!;
            Assert.Contains(caso.Expedientes, x => x.ExpedienteId == judicial);
        }
    }

    [FactConBase]
    public async Task Repetir_no_duplica_ni_modifica()
    {
        var original = await CrearCasoAsync("original");
        var nuevo = await CrearCasoAsync("nuevo");
        var judicial = await CrearJudicialAsync("judicial", TipoExpediente.Principal, original);

        Assert.True((await VincularAsync(nuevo, judicial)).Value!.Creado);
        var repetido = await VincularAsync(nuevo, judicial);
        var yaExistente = await VincularAsync(original, judicial);

        Assert.False(repetido.Value!.Creado);
        Assert.False(yaExistente.Value!.Creado);
        Assert.Equal(new[] { original, nuevo }.Order(), await CasosDeAsync(judicial));
    }

    [FactConBase]
    public async Task Solicitudes_simultaneas_crean_un_solo_vinculo()
    {
        var original = await CrearCasoAsync("original");
        var nuevo = await CrearCasoAsync("nuevo");
        var judicial = await CrearJudicialAsync("judicial", TipoExpediente.Incidente, original);

        var resultados = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => Task.Run(() => VincularAsync(nuevo, judicial)))
        );

        Assert.All(resultados, x => Assert.True(x.IsSuccess, Codigos(x)));
        Assert.Single(resultados, x => x.Value!.Creado);
        Assert.Equal(new[] { original, nuevo }.Order(), await CasosDeAsync(judicial));
    }

    [FactConBase]
    public async Task Dos_principales_simultaneos_en_el_mismo_administrativo_solo_vincula_uno()
    {
        var destino = await CrearCasoAsync("destino");
        var principalA = await CrearJudicialAsync("principal A", TipoExpediente.Principal, await CrearCasoAsync("a"));
        var principalB = await CrearJudicialAsync("principal B", TipoExpediente.Principal, await CrearCasoAsync("b"));

        var resultados = await Task.WhenAll(
            Task.Run(() => VincularAsync(destino, principalA)),
            Task.Run(() => VincularAsync(destino, principalB))
        );

        Assert.Single(resultados, x => x.IsSuccess);
        Assert.Equal(
            ExpedienteErrors.PrincipalDuplicado.Code,
            Assert.Single(resultados, x => x.IsFailure).Errors.Single().Code
        );
    }

    [FactConBase]
    public async Task Mantiene_las_validaciones_de_la_edicion()
    {
        var original = await CrearCasoAsync("original");
        var conPrincipal = await CrearCasoAsync("con principal");
        await CrearJudicialAsync("principal existente", TipoExpediente.Principal, conPrincipal);
        var principal = await CrearJudicialAsync("principal", TipoExpediente.Principal, original);
        var inactivo = await CrearCasoAsync("inactivo", activo: false);

        Assert.Equal(ExpedienteErrors.PrincipalDuplicado.Code, Codigos(await VincularAsync(conPrincipal, principal)));
        Assert.Equal(ExpedienteErrors.CasoNoEncontradoOInactivo.Code, Codigos(await VincularAsync(inactivo, principal)));
        Assert.Equal(ExpedienteErrors.CasoNoEncontradoOInactivo.Code, Codigos(await VincularAsync(long.MaxValue, principal)));
        Assert.Equal(ExpedienteErrors.NoEncontrado.Code, Codigos(await VincularAsync(original, long.MaxValue)));
        Assert.Equal(new[] { original }, await CasosDeAsync(principal));
    }

    private async Task<Result<VinculoCasoExpedienteResponse>> VincularAsync(long casoId, long expedienteId)
    {
        await using var db = _base.CrearContexto();
        return await Expedientes(db).VincularCasoAsync(casoId, expedienteId);
    }

    private async Task<long> CrearCasoAsync(string nombre, bool activo = true)
    {
        await using var db = _base.CrearContexto();
        var caso = new Caso
        {
            Titulo = $"{_marca} {nombre}", FaseInterna = "PRUEBA", FechaCreacion = DateTime.UtcNow, Activo = activo,
        };
        db.Casos.Add(caso);
        await db.SaveChangesAsync();
        return caso.CasoId;
    }

    private async Task<long> CrearJudicialAsync(string nombre, TipoExpediente tipo, params long[] casoIds)
    {
        await using var db = _base.CrearContexto();
        var expediente = new Expediente
        {
            Caratula = $"{_marca} {nombre}", TipoExpediente = tipo, NumeroExpediente = "123/2026",
            EstadoLegal = "En trámite", Activo = true,
            FechaCreacion = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), UsuarioCreacion = "alta",
            FechaModificacion = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc), UsuarioModificacion = "edicion",
        };

        foreach (var casoId in casoIds)
        {
            expediente.Casos.Add(new CasoExpediente { CasoId = casoId, Expediente = expediente });
        }

        db.Expedientes.Add(expediente);
        await db.SaveChangesAsync();
        return expediente.ExpedienteId;
    }

    private async Task<object> LeerJudicialAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        var x = await db.Expedientes.AsNoTracking().SingleAsync(e => e.ExpedienteId == expedienteId);
        return (
            x.Caratula, x.NumeroExpediente, x.EstadoLegal, x.TipoExpediente, x.Activo, x.ExpedientePadreId,
            x.JuzgadoId, x.FechaCreacion, x.UsuarioCreacion, x.FechaModificacion, x.UsuarioModificacion
        );
    }

    private async Task<long[]> CasosDeAsync(long expedienteId)
    {
        await using var db = _base.CrearContexto();
        return await db.CasosExpedientes
            .Where(x => x.ExpedienteId == expedienteId).Select(x => x.CasoId).OrderBy(x => x).ToArrayAsync();
    }

    private static string Codigos<T>(Result<T> result) => string.Join(", ", result.Errors.Select(x => x.Code));

    private static ExpedientesService Expedientes(JuridicoDbContext db)
    {
        var usuario = new UsuarioFalso();
        return new ExpedientesService(
            new ExpedienteRepository(db), new CasoRepository(db), new JuzgadoRepository(db),
            new ReglasVencimientoService(new AgendaRepository(db), usuario), usuario
        );
    }

    private static CasosService Casos(JuridicoDbContext db) => new(
        new CasoRepository(db), new ClienteRepository(db), new UsuarioFalso(),
        new TipoBeneficioRepository(db), new TipoExpedienteAdministrativoRepository(db), new JuzgadoRepository(db)
    );

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "vinculo";
    }
}
