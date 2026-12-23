using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Infrastructure.Persistence.Repositories;

public sealed class CobroRepository : ICobroRepository
{
    private const string CodigoSentencia = TipoExpedienteAdministrativo.CodigoSentenciaJudicial;

    private readonly JuridicoDbContext _dbContext;

    public CobroRepository(JuridicoDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<TipoExpedienteAdministrativo?> ObtenerTipoSentenciaAsync(
        CancellationToken cancellationToken = default
    ) =>
        _dbContext.TiposExpedienteAdministrativo
            .FirstOrDefaultAsync(x => x.Codigo == CodigoSentencia, cancellationToken);

    public Task<Expediente?> ObtenerJudicialConAdministrativosAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    ) =>
        _dbContext.Expedientes
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoExpedienteAdministrativo)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.Clientes)
                        .ThenInclude(x => x.Cliente)
            .AsSplitQuery()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ExpedienteId == expedienteId, cancellationToken);

    public Task<ITransaccion> IniciarAltaAdministrativoAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    ) =>
        // NO KEY UPDATE no choca con el KEY SHARE de las claves foráneas (vínculos, envíos),
        // pero sí con otra alta sobre el mismo judicial.
        TransaccionConBloqueo.IniciarAsync(
            _dbContext,
            cancellationToken,
            $"""
            SELECT 1 FROM "Expedientes"
            WHERE "ExpedienteId" = {expedienteId}
            FOR NO KEY UPDATE
            """
        );

    public Task<long?> ObtenerAdministrativoCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    ) =>
        _dbContext.CasosExpedientes
            .Where(x =>
                x.ExpedienteId == expedienteId
                && x.Caso.Activo
                && x.Caso.TipoExpedienteAdministrativo != null
                && x.Caso.TipoExpedienteAdministrativo.Codigo == CodigoSentencia
            )
            .OrderBy(x => x.CasoId)
            .Select(x => (long?)x.CasoId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task AgregarVinculoAsync(
        long casoId,
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        await _dbContext.CasosExpedientes.AddAsync(
            new CasoExpediente { CasoId = casoId, ExpedienteId = expedienteId },
            cancellationToken
        );
    }

    public Task<ITransaccion> IniciarRegistroEnvioAsync(
        long casoId,
        CancellationToken cancellationToken = default
    ) =>
        TransaccionConBloqueo.IniciarAsync(
            _dbContext,
            cancellationToken,
            $"""
            SELECT 1 FROM "Casos"
            WHERE "CasoId" = {casoId}
            FOR NO KEY UPDATE
            """
        );

    public Task<Caso?> ObtenerAdministrativoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    ) =>
        _dbContext.Casos
            .Include(x => x.TipoExpedienteAdministrativo)
            .Include(x => x.Expedientes)
                .ThenInclude(x => x.Expediente)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.CasoId == casoId, cancellationToken);

    public Task<EnvioCobroExpediente?> ObtenerEnvioPorClaveAsync(
        long casoId,
        string claveSolicitud,
        CancellationToken cancellationToken = default
    ) =>
        ConEnvioCompleto(_dbContext.EnviosCobroExpedientes)
            .FirstOrDefaultAsync(
                x => x.CasoId == casoId && x.ClaveSolicitud == claveSolicitud,
                cancellationToken
            );

    public async Task AgregarEnvioAsync(
        EnvioCobroExpediente envio,
        CancellationToken cancellationToken = default
    )
    {
        await _dbContext.EnviosCobroExpedientes.AddAsync(envio, cancellationToken);
    }

    public Task<ITransaccion> IniciarAnulacionAsync(
        long envioCobroExpedienteId,
        CancellationToken cancellationToken = default
    ) =>
        // Mismo orden que el cambio de estado de Agenda sobre la entrada: envío, después entrada.
        TransaccionConBloqueo.IniciarAsync(
            _dbContext,
            cancellationToken,
            $"""
            SELECT 1 FROM "EnviosCobroExpedientes"
            WHERE "EnvioCobroExpedienteId" = {envioCobroExpedienteId}
            FOR NO KEY UPDATE
            """,
            $"""
            SELECT 1 FROM "EntradasAgenda"
            WHERE "EntradaAgendaId" IN (
                SELECT generacion."EntradaAgendaId"
                FROM "EnviosCobroExpedientes" envio
                JOIN "AgendaGeneracionesReglas" generacion
                    ON generacion."AgendaGeneracionReglaId" = envio."AgendaGeneracionReglaId"
                WHERE envio."EnvioCobroExpedienteId" = {envioCobroExpedienteId}
            )
            FOR NO KEY UPDATE
            """
        );

    public Task<EnvioCobroExpediente?> ObtenerEnvioAsync(
        long envioCobroExpedienteId,
        CancellationToken cancellationToken = default
    ) =>
        ConEnvioCompleto(_dbContext.EnviosCobroExpedientes)
            .FirstOrDefaultAsync(
                x => x.EnvioCobroExpedienteId == envioCobroExpedienteId,
                cancellationToken
            );

    public async Task<IReadOnlyCollection<EnvioCobroExpediente>> ListarEnviosDeAdministrativoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    ) =>
        await ConEnvioCompleto(_dbContext.EnviosCobroExpedientes)
            .Where(x => x.CasoId == casoId)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public Task<bool> ExisteAdministrativoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    ) =>
        _dbContext.Casos.AnyAsync(x => x.CasoId == casoId, cancellationToken);

    public async Task<(IReadOnlyCollection<Caso> Casos, int Total)> BuscarAsync(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirHistoricos,
        DateOnly fechaActual,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    )
    {
        var query = ConstruirConsulta(
            busqueda,
            soloActivos,
            seguimientoVencido,
            incluirHistoricos,
            fechaActual
        );

        var total = await query.CountAsync(cancellationToken);

        // Primero los que tienen un seguimiento vigente abierto, del vencimiento más próximo
        // (o más vencido) al más lejano; al final los que no tienen ninguno (NULLS LAST).
        var ids = await query
            .OrderBy(x => x.EnviosCobro
                .Where(envio =>
                    envio.FechaAnulacion == null
                    && envio.FechaRetiro == null
                    && envio.AgendaGeneracionRegla.EntradaAgenda.Estado != EstadoEntradaAgenda.Completada
                    && envio.AgendaGeneracionRegla.EntradaAgenda.Estado != EstadoEntradaAgenda.Cancelada
                )
                .Min(envio =>
                    envio.AgendaGeneracionRegla.EntradaAgenda.FechaVencimiento
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaFin
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaInicio
                ))
            .ThenBy(x => x.CasoId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => x.CasoId)
            .ToListAsync(cancellationToken);

        if (ids.Count == 0)
        {
            return (Array.Empty<Caso>(), total);
        }

        var casos = await _dbContext.Casos
            .Where(x => ids.Contains(x.CasoId))
            .Include(x => x.TipoExpedienteAdministrativo)
            .Include(x => x.Clientes)
                .ThenInclude(x => x.Cliente)
            .Include(x => x.Expedientes)
                .ThenInclude(x => x.Expediente)
                    .ThenInclude(x => x.Juzgado)
            .Include(x => x.Expedientes)
                .ThenInclude(x => x.Expediente)
                    .ThenInclude(x => x.Casos)
                        .ThenInclude(x => x.Caso)
                            .ThenInclude(x => x.TipoExpedienteAdministrativo)
            .Include(x => x.EnviosCobro)
                .ThenInclude(x => x.AgendaGeneracionRegla)
                    .ThenInclude(x => x.EntradaAgenda)
            .Include(x => x.EnviosCobro)
                .ThenInclude(x => x.Expediente)
                    .ThenInclude(x => x.Juzgado)
            .Include(x => x.EnviosCobro)
                .ThenInclude(x => x.Expediente)
                    .ThenInclude(x => x.Casos)
                        .ThenInclude(x => x.Caso)
                            .ThenInclude(x => x.TipoExpedienteAdministrativo)
            .AsSplitQuery()
            .AsNoTrackingWithIdentityResolution()
            .ToListAsync(cancellationToken);

        var orden = ids.Select((id, indice) => (id, indice)).ToDictionary(x => x.id, x => x.indice);

        return (casos.OrderBy(x => orden[x.CasoId]).ToArray(), total);
    }

    public Task GuardarCambiosAsync(CancellationToken cancellationToken = default) =>
        ViolacionUnicidad.GuardarAsync(_dbContext, cancellationToken);

    public void DescartarCambios()
    {
        _dbContext.ChangeTracker.Clear();
    }

    private static IQueryable<EnvioCobroExpediente> ConEnvioCompleto(
        IQueryable<EnvioCobroExpediente> query
    ) =>
        query
            .Include(x => x.AgendaGeneracionRegla)
                .ThenInclude(x => x.EntradaAgenda);

    // Entran los administrativos SENTENCIA JUDICIAL (aunque no tengan judicial ni envío) y los
    // que tienen algún envío propio: vigente, o de cualquier estado con incluirHistoricos.
    private IQueryable<Caso> ConstruirConsulta(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirHistoricos,
        DateOnly fechaActual
    )
    {
        var query = _dbContext.Casos.AsQueryable();

        if (soloActivos)
        {
            query = query.Where(x => x.Activo);
        }

        query = query.Where(x =>
            (
                x.TipoExpedienteAdministrativo != null
                && x.TipoExpedienteAdministrativo.Codigo == CodigoSentencia
            )
            || x.EnviosCobro.Any(envio =>
                incluirHistoricos
                || (envio.FechaAnulacion == null && envio.FechaRetiro == null)
            )
        );

        if (seguimientoVencido.HasValue)
        {
            // Mismo criterio que Agenda: vencido = envío vigente con seguimiento abierto y fecha pasada.
            // La fecha es la misma que CriteriosAgenda.FechaDeRegla.
            var vencido = seguimientoVencido.Value;
            query = query.Where(x =>
                x.EnviosCobro.Any(envio =>
                    envio.FechaAnulacion == null
                    && envio.FechaRetiro == null
                    && envio.AgendaGeneracionRegla.EntradaAgenda.Estado != EstadoEntradaAgenda.Completada
                    && envio.AgendaGeneracionRegla.EntradaAgenda.Estado != EstadoEntradaAgenda.Cancelada
                    && (envio.AgendaGeneracionRegla.EntradaAgenda.FechaVencimiento
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaFin
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaInicio)
                        < fechaActual
                ) == vencido
            );
        }

        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            var patron = $"%{busqueda.Trim()}%";

            query = query.Where(x =>
                EF.Functions.ILike(x.Titulo, patron)
                || (x.NumeroExpedienteAnses != null && EF.Functions.ILike(x.NumeroExpedienteAnses, patron))
                || (x.NumeroBeneficio != null && EF.Functions.ILike(x.NumeroBeneficio, patron))
                || x.Clientes.Any(relacion =>
                    EF.Functions.ILike(relacion.Cliente.Nombre, patron)
                    || EF.Functions.ILike(relacion.Cliente.Apellido, patron)
                    || EF.Functions.ILike(relacion.Cliente.Apellido + ", " + relacion.Cliente.Nombre, patron)
                    || EF.Functions.ILike(relacion.Cliente.Nombre + " " + relacion.Cliente.Apellido, patron)
                    || (relacion.Cliente.Dni != null && EF.Functions.ILike(relacion.Cliente.Dni, patron))
                    || (relacion.Cliente.Cuil != null && EF.Functions.ILike(relacion.Cliente.Cuil, patron))
                )
                || x.Expedientes.Any(relacion =>
                    (relacion.Expediente.NumeroExpediente != null
                        && EF.Functions.ILike(relacion.Expediente.NumeroExpediente, patron))
                    || EF.Functions.ILike(relacion.Expediente.Caratula, patron)
                    || (relacion.Expediente.Juzgado != null
                        && EF.Functions.ILike(relacion.Expediente.Juzgado.Nombre, patron))
                )
                || x.EnviosCobro.Any(envio =>
                    (envio.Expediente.NumeroExpediente != null
                        && EF.Functions.ILike(envio.Expediente.NumeroExpediente, patron))
                    || EF.Functions.ILike(envio.Expediente.Caratula, patron)
                )
            );
        }

        return query;
    }
}
