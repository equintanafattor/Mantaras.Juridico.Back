using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Common.Interfaces;

public interface IAgendaRepository
{
    Task<OpcionesAgendaResponse> ObtenerOpcionesAsync(CancellationToken cancellationToken = default);

    Task<EntradaAgenda?> ObtenerPorIdAsync(
        long entradaAgendaId,
        bool seguimiento = true,
        CancellationToken cancellationToken = default
    );

    // Abre una transacción y bloquea la entrada frente a otras modificaciones.
    // Hay que leerla después de llamar a este método.
    Task<ITransaccion> IniciarCambioEstadoAsync(
        long entradaAgendaId,
        CancellationToken cancellationToken = default
    );

    // De las entradas indicadas, las que son el seguimiento de un envío de cobro retirado o
    // anulado: no se reabren ni se posponen.
    Task<IReadOnlySet<long>> ObtenerRetiradasDeCobroAsync(
        IReadOnlyCollection<long> entradaAgendaIds,
        CancellationToken cancellationToken = default
    );

    // De las entradas indicadas, las generadas por una regla. El valor indica si además
    // son el seguimiento de un envío de cobro (retirado o no).
    Task<IReadOnlyDictionary<long, bool>> ObtenerGeneradasPorReglaAsync(
        IReadOnlyCollection<long> entradaAgendaIds,
        CancellationToken cancellationToken = default
    );

    // Solo los datos de la entrada, sin relaciones.
    Task<EntradaAgenda?> ObtenerPorClaveIdempotenciaAsync(
        string claveIdempotencia,
        CancellationToken cancellationToken = default
    );

    Task<bool> FueGeneradaPorReglaAsync(
        long entradaAgendaId,
        CancellationToken cancellationToken = default
    );

    // Carga los avisos de una entrada que está en seguimiento.
    Task CargarRecordatoriosAsync(
        EntradaAgenda entrada,
        CancellationToken cancellationToken = default
    );

    Task<TipoEntradaAgenda?> ObtenerTipoPorIdAsync(
        long tipoEntradaAgendaId,
        CancellationToken cancellationToken = default
    );

    Task<bool> ExistenClientesActivosAsync(
        IReadOnlyCollection<long> clienteIds,
        CancellationToken cancellationToken = default
    );

    Task<bool> ExistenCasosActivosAsync(
        IReadOnlyCollection<long> casoIds,
        CancellationToken cancellationToken = default
    );

    Task<bool> ExistenExpedientesActivosAsync(
        IReadOnlyCollection<long> expedienteIds,
        CancellationToken cancellationToken = default
    );

    Task<bool> ExistenUsuariosActivosAsync(
        IReadOnlyCollection<long> usuarioIds,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyCollection<EntradaAgenda>> BuscarAsync(
        BuscarAgendaRequest filtro,
        CancellationToken cancellationToken = default
    );

    Task<int> ContarAsync(
        BuscarAgendaRequest filtro,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyDictionary<long, string>> ObtenerNombresUsuariosAsync(
        IReadOnlyCollection<long> usuarioIds,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyCollection<ReglaVencimiento>> ObtenerReglasAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default
    );

    Task<ReglaVencimiento?> ObtenerReglaPorIdAsync(
        long reglaVencimientoId,
        bool seguimiento = true,
        CancellationToken cancellationToken = default
    );

    Task<ReglaVencimiento?> ObtenerReglaPorCodigoAsync(
        string codigo,
        CancellationToken cancellationToken = default
    );

    Task<bool> ExisteNombreReglaAsync(
        string nombre,
        long? reglaVencimientoIdExcluir = null,
        CancellationToken cancellationToken = default
    );

    Task<AgendaGeneracionRegla?> ObtenerGeneracionPorClaveAsync(
        string claveIdempotencia,
        CancellationToken cancellationToken = default
    );

    Task<Observacion?> ObtenerObservacionPorIdAsync(
        long observacionId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyCollection<DateOnly>> ObtenerDiasInhabilesActivosAsync(
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyCollection<int>> ObtenerAniosConCalendarioAsync(
        int desde,
        int hasta,
        CancellationToken cancellationToken = default
    );

    Task AgregarReglaAsync(
        ReglaVencimiento regla,
        CancellationToken cancellationToken = default
    );

    Task AgregarGeneracionAsync(
        AgendaGeneracionRegla generacion,
        CancellationToken cancellationToken = default
    );

    Task AgregarAsync(
        EntradaAgenda entrada,
        CancellationToken cancellationToken = default
    );

    // Lanza RegistroConcurrenteException si un índice único rechaza el guardado.
    Task GuardarCambiosAsync(
        CancellationToken cancellationToken = default
    );

    // Descarta lo pendiente del contexto para reintentar con datos frescos.
    void DescartarCambios();
}
