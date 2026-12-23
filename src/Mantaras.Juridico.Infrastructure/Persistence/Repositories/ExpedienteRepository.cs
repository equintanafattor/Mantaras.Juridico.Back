using System.Linq.Expressions;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Infrastructure.Persistence.Repositories;

public sealed class ExpedienteRepository : IExpedienteRepository
{
    private readonly JuridicoDbContext _dbContext;

    public ExpedienteRepository(JuridicoDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Expediente?> ObtenerPorIdAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext
            .Expedientes
            .Include(x => x.Juzgado)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoBeneficio)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoExpedienteAdministrativo)
            .Include(x => x.EnviosCobro.Where(envio => envio.Activo))
                .ThenInclude(x => x.AgendaGeneracionRegla)
                    .ThenInclude(x => x.EntradaAgenda)
            .FirstOrDefaultAsync(
                x => x.ExpedienteId == expedienteId,
                cancellationToken
            );
    }

    public Task<Expediente?> ObtenerDetallePorIdAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext
            .Expedientes.AsNoTracking()
            .Include(x => x.Juzgado)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoBeneficio)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoExpedienteAdministrativo)
            .Include(x => x.EnviosCobro.Where(envio => envio.Activo))
                .ThenInclude(x => x.AgendaGeneracionRegla)
                    .ThenInclude(x => x.EntradaAgenda)
            .Include(x => x.ExpedientePadre)
            .Include(x => x.ExpedientesDerivados)
            .FirstOrDefaultAsync(
                x => x.ExpedienteId == expedienteId,
                cancellationToken
            );
    }

    public async Task AgregarAsync(
        Expediente expediente,
        CancellationToken cancellationToken = default
    )
    {
        await _dbContext.Expedientes.AddAsync(
            expediente,
            cancellationToken
        );
    }

    public async Task<IReadOnlyCollection<Expediente>> BuscarAsync(
        long? casoId,
        long? juzgadoId,
        string? busqueda,
        bool soloActivos,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    )
    {
        var query = ConstruirConsulta(
            casoId,
            juzgadoId,
            busqueda,
            soloActivos
        );

        return await query
            .Include(x => x.Juzgado)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoBeneficio)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoExpedienteAdministrativo)
            // Clientes de los casos para resolver el cliente principal, en la misma consulta.
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.Clientes)
                        .ThenInclude(x => x.Cliente)
            .Include(x => x.EnviosCobro.Where(envio => envio.Activo))
                .ThenInclude(x => x.AgendaGeneracionRegla)
                    .ThenInclude(x => x.EntradaAgenda)
            .OrderByDescending(x => x.FechaCreacion)
            .ThenBy(x => x.Caratula)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public Task<int> ContarAsync(
        long? casoId,
        long? juzgadoId,
        string? busqueda,
        bool soloActivos,
        CancellationToken cancellationToken = default
    )
    {
        return ConstruirConsulta(
            casoId,
            juzgadoId,
            busqueda,
            soloActivos
        ).CountAsync(cancellationToken);
    }

    public Task<bool> TieneDerivadosActivosAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.Expedientes.AnyAsync(
            x =>
                x.ExpedientePadreId == expedienteId
                && x.Activo,
            cancellationToken
        );
    }

    public Task<bool> ExistePrincipalAsync(
        IReadOnlyCollection<long> casoIds,
        long? expedienteIdExcluir = null,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.Expedientes.AnyAsync(
            x =>
                x.TipoExpediente == TipoExpediente.Principal
                && x.Casos.Any(relacion => casoIds.Contains(relacion.CasoId))
                && (
                    !expedienteIdExcluir.HasValue
                    || x.ExpedienteId != expedienteIdExcluir.Value
                ),
            cancellationToken
        );
    }

    // ---- Contrato anterior de cobro por judicial (GET /api/expedientes/cobro) ----

    public async Task<IReadOnlyCollection<Expediente>> BuscarCobroAsync(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirRetirados,
        DateOnly fechaActual,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    )
    {
        return await ConstruirConsultaCobro(
            busqueda,
            soloActivos,
            seguimientoVencido,
            incluirRetirados,
            fechaActual
        )
            .Include(x => x.Juzgado)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoBeneficio)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.TipoExpedienteAdministrativo)
            // Clientes de los casos para resolver el cliente principal, en la misma consulta.
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
                    .ThenInclude(x => x.Clientes)
                        .ThenInclude(x => x.Cliente)
            .Include(x => x.EnviosCobro.Where(envio => envio.Activo))
                .ThenInclude(x => x.AgendaGeneracionRegla)
                    .ThenInclude(x => x.EntradaAgenda)
            // Primero por el seguimiento más próximo de los envíos vigentes; los judiciales que
            // solo tienen envíos retirados o anulados, después, por la fecha de esos envíos.
            .OrderBy(x => x.EnviosCobro
                .Where(envio => envio.Activo && envio.FechaRetiro == null && envio.FechaAnulacion == null)
                .Min(envio =>
                    envio.AgendaGeneracionRegla.EntradaAgenda.FechaVencimiento
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaFin
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaInicio
                ))
            .ThenBy(x => x.EnviosCobro
                .Where(envio => envio.Activo)
                .Min(envio =>
                    envio.AgendaGeneracionRegla.EntradaAgenda.FechaVencimiento
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaFin
                        ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaInicio
                ))
            .ThenBy(x => x.ExpedienteId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public Task<int> ContarCobroAsync(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirRetirados,
        DateOnly fechaActual,
        CancellationToken cancellationToken = default
    )
    {
        return ConstruirConsultaCobro(
            busqueda,
            soloActivos,
            seguimientoVencido,
            incluirRetirados,
            fechaActual
        ).CountAsync(cancellationToken);
    }

    public Task<ITransaccion> IniciarRegistroCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        return TransaccionConBloqueo.IniciarAsync(
            _dbContext,
            cancellationToken,
            $"""
            SELECT 1 FROM "Expedientes"
            WHERE "ExpedienteId" = {expedienteId}
            FOR NO KEY UPDATE
            """
        );
    }

    public Task<ITransaccion> IniciarRetiroCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        // Mismo orden que la anulación (envío, después entrada): no se cruzan.
        return TransaccionConBloqueo.IniciarAsync(
            _dbContext,
            cancellationToken,
            $"""
            SELECT 1 FROM "EnviosCobroExpedientes"
            WHERE "ExpedienteId" = {expedienteId} AND "Activo"
            ORDER BY "EnvioCobroExpedienteId"
            FOR NO KEY UPDATE
            """,
            $"""
            SELECT 1 FROM "EntradasAgenda"
            WHERE "EntradaAgendaId" IN (
                SELECT generacion."EntradaAgendaId"
                FROM "EnviosCobroExpedientes" envio
                JOIN "AgendaGeneracionesReglas" generacion
                    ON generacion."AgendaGeneracionReglaId" = envio."AgendaGeneracionReglaId"
                WHERE envio."ExpedienteId" = {expedienteId} AND envio."Activo"
            )
            ORDER BY "EntradaAgendaId"
            FOR NO KEY UPDATE
            """
        );
    }

    private IQueryable<Expediente> ConstruirConsultaCobro(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirRetirados,
        DateOnly fechaActual
    )
    {
        // Para el contrato anterior, un envío anulado cuenta como retirado.
        var query = ConstruirConsulta(null, null, busqueda, soloActivos)
            .Where(x => x.EnviosCobro.Any(envio =>
                envio.Activo
                && (incluirRetirados || (envio.FechaRetiro == null && envio.FechaAnulacion == null))
            ));

        // Mismo criterio que Agenda: vencido = entrada abierta con fecha pasada (CriteriosAgenda.FechaDeRegla).
        Expression<Func<Expediente, bool>> vencido = x => x.EnviosCobro.Any(envio =>
            envio.Activo
            && envio.FechaRetiro == null
            && envio.FechaAnulacion == null
            && envio.AgendaGeneracionRegla.EntradaAgenda.Estado != EstadoEntradaAgenda.Completada
            && envio.AgendaGeneracionRegla.EntradaAgenda.Estado != EstadoEntradaAgenda.Cancelada
            && (envio.AgendaGeneracionRegla.EntradaAgenda.FechaVencimiento
                ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaFin
                ?? envio.AgendaGeneracionRegla.EntradaAgenda.FechaInicio)
                < fechaActual
        );

        return seguimientoVencido switch
        {
            true => query.Where(vencido),
            // No vencidos: abiertos sin vencer y también los cerrados, retirados y anulados.
            false => query.Where(Negar(vencido)),
            null => query,
        };
    }

    private static Expression<Func<T, bool>> Negar<T>(Expression<Func<T, bool>> condicion) =>
        Expression.Lambda<Func<T, bool>>(Expression.Not(condicion.Body), condicion.Parameters);

    public Task<ITransaccion> IniciarVinculoCasoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    )
    {
        // NO KEY UPDATE no choca con el KEY SHARE de las claves foráneas,
        // pero sí con otro vínculo sobre el mismo administrativo.
        return TransaccionConBloqueo.IniciarAsync(
            _dbContext,
            cancellationToken,
            $"""
            SELECT 1 FROM "Casos"
            WHERE "CasoId" = {casoId}
            FOR NO KEY UPDATE
            """
        );
    }

    public Task GuardarCambiosAsync(
        CancellationToken cancellationToken = default
    )
    {
        return ViolacionUnicidad.GuardarAsync(_dbContext, cancellationToken);
    }

    public void DescartarCambios()
    {
        _dbContext.ChangeTracker.Clear();
    }

    private IQueryable<Expediente> ConstruirConsulta(
        long? casoId,
        long? juzgadoId,
        string? busqueda,
        bool soloActivos
    )
    {
        var query = _dbContext.Expedientes.AsQueryable();

        if (soloActivos)
        {
            query = query.Where(x => x.Activo);
        }

        if (casoId.HasValue)
        {
            query = query.Where(x =>
                x.Casos.Any(relacion => relacion.CasoId == casoId.Value)
            );
        }

        // Por identificador, sin mirar si el juzgado está activo: un juzgado dado
        // de baja conserva sus expedientes y se puede seguir consultando.
        if (juzgadoId.HasValue)
        {
            query = query.Where(x => x.JuzgadoId == juzgadoId.Value);
        }

        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            var termino = busqueda.Trim();

            query = query.Where(x =>
                (
                    x.NumeroExpediente != null
                    && EF.Functions.ILike(
                        x.NumeroExpediente,
                        $"%{termino}%"
                    )
                )
                || EF.Functions.ILike(
                    x.Caratula,
                    $"%{termino}%"
                )
                || (
                    x.Juzgado != null
                    && EF.Functions.ILike(
                        x.Juzgado.Nombre,
                        $"%{termino}%"
                    )
                )
                || (
                    x.EstadoLegal != null
                    && EF.Functions.ILike(
                        x.EstadoLegal,
                        $"%{termino}%"
                    )
                ) || x.HistorialObservaciones.Any(
                    observacion =>
                        EF.Functions.ILike(
                            observacion.Texto,
                            $"%{termino}%"
                        )
                )
                || x.Casos.Any(casoExpediente =>
                    EF.Functions.ILike(
                        casoExpediente.Caso.Titulo,
                        $"%{termino}%"
                    )
                    || casoExpediente.Caso.Clientes.Any(relacion =>
                        EF.Functions.ILike(
                            relacion.Cliente.Nombre,
                            $"%{termino}%"
                        )
                        || EF.Functions.ILike(
                            relacion.Cliente.Apellido,
                            $"%{termino}%"
                        )
                        || EF.Functions.ILike(
                            relacion.Cliente.Apellido + ", " + relacion.Cliente.Nombre,
                            $"%{termino}%"
                        )
                        || EF.Functions.ILike(
                            relacion.Cliente.Nombre + " " + relacion.Cliente.Apellido,
                            $"%{termino}%"
                        )
                        || (
                            relacion.Cliente.Dni != null
                            && EF.Functions.ILike(
                                relacion.Cliente.Dni,
                                $"%{termino}%"
                            )
                        )
                        || (
                            relacion.Cliente.Cuil != null
                            && EF.Functions.ILike(
                                relacion.Cliente.Cuil,
                                $"%{termino}%"
                            )
                        )
                    )
                )
            );
        }

        return query;
    }
}
