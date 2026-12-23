using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Infrastructure.Persistence.Repositories;

public sealed class AgendaRepository : IAgendaRepository
{
    private readonly JuridicoDbContext _dbContext;

    public AgendaRepository(JuridicoDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<OpcionesAgendaResponse> ObtenerOpcionesAsync(CancellationToken cancellationToken = default)
    {
        var tipos = await _dbContext.TiposEntradaAgenda.AsNoTracking()
            .OrderBy(x => x.Nombre)
            .Select(x => new OpcionTipoEntradaAgendaResponse
            {
                Id = x.TipoEntradaAgendaId,
                Nombre = x.Nombre,
                Activo = x.Activo,
                ClasePredeterminada = x.ClasePredeterminada,
            })
            .ToListAsync(cancellationToken);
        var responsables = await _dbContext.Users.AsNoTracking()
            .OrderBy(x => x.Nombre).ThenBy(x => x.Id)
            .Select(x => new OpcionAgendaResponse { Id = x.Id, Nombre = x.Nombre, Activo = x.Activo })
            .ToListAsync(cancellationToken);
        return new OpcionesAgendaResponse { TiposEntrada = tipos, Responsables = responsables };
    }

    public Task<EntradaAgenda?> ObtenerPorIdAsync(
        long entradaAgendaId,
        bool seguimiento = true,
        CancellationToken cancellationToken = default
    )
    {
        var query = _dbContext
            .EntradasAgenda
            .Include(x => x.TipoEntrada)
            .Include(x => x.Clientes)
                .ThenInclude(x => x.Cliente)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
            .Include(x => x.Expedientes)
                .ThenInclude(x => x.Expediente)
            .Include(x => x.Responsables)
            .AsSplitQuery()
            .AsQueryable();

        if (!seguimiento)
        {
            query = query.AsNoTracking();
        }

        return query.FirstOrDefaultAsync(
            x => x.EntradaAgendaId == entradaAgendaId,
            cancellationToken
        );
    }

    public Task<ITransaccion> IniciarCambioEstadoAsync(
        long entradaAgendaId,
        CancellationToken cancellationToken = default
    )
    {
        return TransaccionConBloqueo.IniciarAsync(
            _dbContext,
            cancellationToken,
            $"""
            SELECT 1 FROM "EntradasAgenda"
            WHERE "EntradaAgendaId" = {entradaAgendaId}
            FOR NO KEY UPDATE
            """
        );
    }

    public async Task<IReadOnlySet<long>> ObtenerRetiradasDeCobroAsync(
        IReadOnlyCollection<long> entradaAgendaIds,
        CancellationToken cancellationToken = default
    )
    {
        if (entradaAgendaIds.Count == 0)
        {
            return new HashSet<long>();
        }

        var ids = await _dbContext.EnviosCobroExpedientes
            .Where(x =>
                (x.FechaRetiro != null || x.FechaAnulacion != null)
                && entradaAgendaIds.Contains(x.AgendaGeneracionRegla.EntradaAgendaId)
            )
            .Select(x => x.AgendaGeneracionRegla.EntradaAgendaId)
            .ToListAsync(cancellationToken);

        return ids.ToHashSet();
    }

    public async Task<IReadOnlyDictionary<long, bool>> ObtenerGeneradasPorReglaAsync(
        IReadOnlyCollection<long> entradaAgendaIds,
        CancellationToken cancellationToken = default
    )
    {
        if (entradaAgendaIds.Count == 0)
        {
            return new Dictionary<long, bool>();
        }

        var generadas = await _dbContext.AgendaGeneracionesReglas
            .Where(x => entradaAgendaIds.Contains(x.EntradaAgendaId))
            .Select(x => new
            {
                x.EntradaAgendaId,
                Cobro = _dbContext.EnviosCobroExpedientes
                    .Any(e => e.AgendaGeneracionReglaId == x.AgendaGeneracionReglaId),
            })
            .ToListAsync(cancellationToken);

        return generadas
            .GroupBy(x => x.EntradaAgendaId)
            .ToDictionary(g => g.Key, g => g.Any(x => x.Cobro));
    }

    public Task<EntradaAgenda?> ObtenerPorClaveIdempotenciaAsync(
        string claveIdempotencia,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.EntradasAgenda
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.ClaveIdempotencia == claveIdempotencia,
                cancellationToken
            );
    }

    public Task<bool> FueGeneradaPorReglaAsync(
        long entradaAgendaId,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.AgendaGeneracionesReglas.AnyAsync(
            x => x.EntradaAgendaId == entradaAgendaId,
            cancellationToken
        );
    }

    public Task CargarRecordatoriosAsync(
        EntradaAgenda entrada,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.Entry(entrada)
            .Collection(x => x.Recordatorios)
            .LoadAsync(cancellationToken);
    }

    public Task<TipoEntradaAgenda?> ObtenerTipoPorIdAsync(
        long tipoEntradaAgendaId,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.TiposEntradaAgenda
            .Include(x => x.RecordatoriosPredeterminados)
            .FirstOrDefaultAsync(
                x => x.TipoEntradaAgendaId == tipoEntradaAgendaId,
                cancellationToken
            );
    }

    public Task<bool> ExistenClientesActivosAsync(
        IReadOnlyCollection<long> clienteIds,
        CancellationToken cancellationToken = default
    )
    {
        return CoincidenTodosAsync(
            clienteIds,
            _dbContext.Clientes.Where(x => x.Activo).Select(x => x.ClienteId),
            cancellationToken
        );
    }

    public Task<bool> ExistenCasosActivosAsync(
        IReadOnlyCollection<long> casoIds,
        CancellationToken cancellationToken = default
    )
    {
        return CoincidenTodosAsync(
            casoIds,
            _dbContext.Casos.Where(x => x.Activo).Select(x => x.CasoId),
            cancellationToken
        );
    }

    public Task<bool> ExistenExpedientesActivosAsync(
        IReadOnlyCollection<long> expedienteIds,
        CancellationToken cancellationToken = default
    )
    {
        return CoincidenTodosAsync(
            expedienteIds,
            _dbContext.Expedientes.Where(x => x.Activo).Select(x => x.ExpedienteId),
            cancellationToken
        );
    }

    public Task<bool> ExistenUsuariosActivosAsync(
        IReadOnlyCollection<long> usuarioIds,
        CancellationToken cancellationToken = default
    )
    {
        return CoincidenTodosAsync(
            usuarioIds,
            _dbContext.Users.Where(x => x.Activo).Select(x => x.Id),
            cancellationToken
        );
    }

    public async Task<IReadOnlyCollection<EntradaAgenda>> BuscarAsync(
        BuscarAgendaRequest filtro,
        CancellationToken cancellationToken = default
    )
    {
        var query = ConstruirConsulta(filtro)
            .Include(x => x.TipoEntrada)
            .Include(x => x.Clientes)
                .ThenInclude(x => x.Cliente)
            .Include(x => x.Casos)
                .ThenInclude(x => x.Caso)
            .Include(x => x.Expedientes)
                .ThenInclude(x => x.Expediente)
            .Include(x => x.Responsables);

        // PostgreSQL ordena los null al final en orden ascendente: las entradas sin fecha
        // quedan últimas en ambos casos.
        var ordenada = filtro.Orden == OrdenAgenda.Referencia
            ? query
                .OrderBy(x => x.FechaVencimiento ?? x.FechaFin ?? x.FechaInicio)
                .ThenBy(x => x.FechaVencimiento.HasValue
                    ? x.HoraVencimiento
                    : x.FechaFin.HasValue ? x.HoraFin : x.HoraInicio)
                .ThenByDescending(x => x.Prioridad)
                .ThenBy(x => x.EntradaAgendaId)
            : query
                .OrderBy(x => x.FechaInicio)
                .ThenBy(x => x.HoraInicio)
                .ThenBy(x => x.EntradaAgendaId);

        return await ordenada
            .Skip((filtro.Page - 1) * filtro.PageSize)
            .Take(filtro.PageSize)
            .AsSplitQuery()
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public Task<int> ContarAsync(
        BuscarAgendaRequest filtro,
        CancellationToken cancellationToken = default
    )
    {
        return ConstruirConsulta(filtro).CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, string>> ObtenerNombresUsuariosAsync(
        IReadOnlyCollection<long> usuarioIds,
        CancellationToken cancellationToken = default
    )
    {
        if (usuarioIds.Count == 0)
        {
            return new Dictionary<long, string>();
        }

        return await _dbContext.Users
            .Where(x => usuarioIds.Contains(x.Id))
            .AsNoTracking()
            .ToDictionaryAsync(
                x => x.Id,
                x => x.Nombre,
                cancellationToken
            );
    }

    public async Task<IReadOnlyCollection<ReglaVencimiento>> ObtenerReglasAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default
    )
    {
        var query = _dbContext.ReglasVencimiento.AsQueryable();

        if (soloActivas)
        {
            query = query.Where(x => x.Activo);
        }

        return await query
            .Include(x => x.TipoEntrada)
            .OrderByDescending(x => x.Activo)
            .ThenBy(x => x.Nombre)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public Task<ReglaVencimiento?> ObtenerReglaPorIdAsync(
        long reglaVencimientoId,
        bool seguimiento = true,
        CancellationToken cancellationToken = default
    )
    {
        var query = _dbContext.ReglasVencimiento
            .Include(x => x.TipoEntrada)
                .ThenInclude(x => x.RecordatoriosPredeterminados)
            .Include(x => x.RecordatoriosPredeterminados)
            .AsQueryable();

        if (!seguimiento)
        {
            query = query.AsNoTracking();
        }

        return query.FirstOrDefaultAsync(
            x => x.ReglaVencimientoId == reglaVencimientoId,
            cancellationToken
        );
    }

    public Task<ReglaVencimiento?> ObtenerReglaPorCodigoAsync(
        string codigo,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.ReglasVencimiento
            .Include(x => x.TipoEntrada)
                .ThenInclude(x => x.RecordatoriosPredeterminados)
            .Include(x => x.RecordatoriosPredeterminados)
            .FirstOrDefaultAsync(
                x => x.Codigo == codigo,
                cancellationToken
            );
    }

    public Task<bool> ExisteNombreReglaAsync(
        string nombre,
        long? reglaVencimientoIdExcluir = null,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.ReglasVencimiento.AnyAsync(
            x =>
                EF.Functions.ILike(x.Nombre, nombre)
                && (
                    !reglaVencimientoIdExcluir.HasValue
                    || x.ReglaVencimientoId != reglaVencimientoIdExcluir.Value
                ),
            cancellationToken
        );
    }

    public Task<AgendaGeneracionRegla?> ObtenerGeneracionPorClaveAsync(
        string claveIdempotencia,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.AgendaGeneracionesReglas
            .Include(x => x.ReglaVencimiento)
            .Include(x => x.EntradaAgenda)
                .ThenInclude(x => x.TipoEntrada)
            .Include(x => x.EntradaAgenda)
                .ThenInclude(x => x.Clientes)
            .Include(x => x.EntradaAgenda)
                .ThenInclude(x => x.Casos)
            .Include(x => x.EntradaAgenda)
                .ThenInclude(x => x.Expedientes)
            .Include(x => x.EntradaAgenda)
                .ThenInclude(x => x.Responsables)
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.ClaveIdempotencia == claveIdempotencia,
                cancellationToken
            );
    }

    public Task<Observacion?> ObtenerObservacionPorIdAsync(
        long observacionId,
        CancellationToken cancellationToken = default
    )
    {
        return _dbContext.Observaciones
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.ObservacionId == observacionId,
                cancellationToken
            );
    }

    public async Task<IReadOnlyCollection<DateOnly>>
        ObtenerDiasInhabilesActivosAsync(
            CancellationToken cancellationToken = default
        )
    {
        return await _dbContext.DiasInhabiles
            .AsNoTracking()
            .Where(x => x.Activo)
            .Select(x => x.Fecha)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<int>> ObtenerAniosConCalendarioAsync(
        int desde,
        int hasta,
        CancellationToken cancellationToken = default
    )
    {
        return await _dbContext.CalendariosFeriadosImportados
            .AsNoTracking()
            .Where(x => x.Anio >= desde && x.Anio <= hasta)
            .Select(x => x.Anio)
            .ToArrayAsync(cancellationToken);
    }

    public async Task AgregarReglaAsync(
        ReglaVencimiento regla,
        CancellationToken cancellationToken = default
    )
    {
        await _dbContext.ReglasVencimiento.AddAsync(
            regla,
            cancellationToken
        );
    }

    public async Task AgregarGeneracionAsync(
        AgendaGeneracionRegla generacion,
        CancellationToken cancellationToken = default
    )
    {
        await _dbContext.AgendaGeneracionesReglas.AddAsync(
            generacion,
            cancellationToken
        );
    }

    public async Task AgregarAsync(
        EntradaAgenda entrada,
        CancellationToken cancellationToken = default
    )
    {
        await _dbContext.EntradasAgenda.AddAsync(entrada, cancellationToken);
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

    private static async Task<bool> CoincidenTodosAsync(
        IReadOnlyCollection<long> ids,
        IQueryable<long> query,
        CancellationToken cancellationToken
    )
    {
        if (ids.Count == 0)
        {
            return true;
        }

        var unicos = ids.Distinct().ToArray();
        var cantidad = await query.CountAsync(
            id => unicos.Contains(id),
            cancellationToken
        );

        return cantidad == unicos.Length;
    }

    private IQueryable<EntradaAgenda> ConstruirConsulta(BuscarAgendaRequest filtro)
    {
        var desde = filtro.Desde;
        var hasta = filtro.Hasta;
        var tipoEntradaAgendaId = filtro.TipoEntradaAgendaId;
        var estado = filtro.Estado;
        var responsableId = filtro.ResponsableId;
        var clienteId = filtro.ClienteId;
        var casoId = filtro.CasoId;
        var expedienteId = filtro.ExpedienteId;
        var busqueda = filtro.Busqueda;
        var incluirVencimientos = filtro.IncluirVencimientos;
        var incluirSinFecha = filtro.IncluirSinFecha;
        var soloActivos = filtro.SoloActivos;

        var query = _dbContext.EntradasAgenda.AsQueryable();

        if (soloActivos)
        {
            query = query.Where(x => x.Activo);
        }

        if (incluirVencimientos)
        {
            query = query.Where(x =>
                (incluirSinFecha && x.FechaInicio == null)
                || ((!desde.HasValue || (x.FechaFin ?? x.FechaInicio) >= desde.Value)
                    && (!hasta.HasValue || x.FechaInicio <= hasta.Value))
                || (x.FechaVencimiento.HasValue
                    && (!desde.HasValue || x.FechaVencimiento.Value >= desde.Value)
                    && (!hasta.HasValue || x.FechaVencimiento.Value <= hasta.Value))
            );
        }
        else
        {
            if (desde.HasValue)
            {
                query = query.Where(x =>
                    (incluirSinFecha && x.FechaInicio == null)
                    || (x.FechaFin ?? x.FechaInicio) >= desde.Value
                );
            }

            if (hasta.HasValue)
            {
                query = query.Where(x =>
                    (incluirSinFecha && x.FechaInicio == null)
                    || x.FechaInicio <= hasta.Value
                );
            }
        }

        if (tipoEntradaAgendaId.HasValue)
        {
            query = query.Where(x =>
                x.TipoEntradaAgendaId == tipoEntradaAgendaId.Value
            );
        }

        if (estado.HasValue)
        {
            query = query.Where(x => x.Estado == estado.Value);
        }

        if (filtro.SoloAbiertas)
        {
            query = query.Where(CriteriosAgenda.Abierta());
        }

        if (responsableId.HasValue)
        {
            query = query.Where(x =>
                x.Responsables.Any(r => r.UsuarioId == responsableId.Value)
            );
        }

        if (clienteId.HasValue)
        {
            query = query.Where(x =>
                x.Clientes.Any(r => r.ClienteId == clienteId.Value)
            );
        }

        if (casoId.HasValue)
        {
            query = query.Where(x =>
                x.Casos.Any(r => r.CasoId == casoId.Value)
            );
        }

        if (expedienteId.HasValue)
        {
            query = query.Where(x =>
                x.Expedientes.Any(r => r.ExpedienteId == expedienteId.Value)
            );
        }

        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            var termino = busqueda.Trim();

            query = query.Where(x =>
                EF.Functions.ILike(x.Titulo, $"%{termino}%")
                || (
                    x.Descripcion != null
                    && EF.Functions.ILike(x.Descripcion, $"%{termino}%")
                )
                || x.Clientes.Any(r =>
                    EF.Functions.ILike(r.Cliente.Nombre, $"%{termino}%")
                    || EF.Functions.ILike(r.Cliente.Apellido, $"%{termino}%")
                )
                || x.Casos.Any(r =>
                    EF.Functions.ILike(r.Caso.Titulo, $"%{termino}%")
                )
                || x.Expedientes.Any(r =>
                    EF.Functions.ILike(r.Expediente.Caratula, $"%{termino}%")
                    || (
                        r.Expediente.NumeroExpediente != null
                        && EF.Functions.ILike(
                            r.Expediente.NumeroExpediente,
                            $"%{termino}%"
                        )
                    )
                )
            );
        }

        return query;
    }
}
