using Mantaras.Juridico.Domain.Entities;

namespace Mantaras.Juridico.Application.Common.Interfaces;

public interface IExpedienteRepository
{
    Task<Expediente?> ObtenerPorIdAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task<Expediente?> ObtenerDetallePorIdAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task AgregarAsync(
        Expediente expediente,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyCollection<Expediente>> BuscarAsync(
        long? casoId,
        long? juzgadoId,
        string? busqueda,
        bool soloActivos,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    );

    Task<int> ContarAsync(
        long? casoId,
        long? juzgadoId,
        string? busqueda,
        bool soloActivos,
        CancellationToken cancellationToken = default
    );

    // Abre una transacción y bloquea el administrativo: los vínculos simultáneos
    // con el mismo administrativo se ordenan. Hay que leer los datos después.
    Task<ITransaccion> IniciarVinculoCasoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    );

    // ---- Contrato anterior de cobro por judicial ----

    Task<IReadOnlyCollection<Expediente>> BuscarCobroAsync(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirRetirados,
        DateOnly fechaActual,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    );

    Task<int> ContarCobroAsync(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirRetirados,
        DateOnly fechaActual,
        CancellationToken cancellationToken = default
    );

    // Abre una transacción y bloquea el judicial. Serializa los registros de envío por PUT.
    Task<ITransaccion> IniciarRegistroCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    // Abre una transacción y bloquea, en este orden, los envíos de cobro vigentes del judicial
    // y sus entradas de Agenda. Hay que leer el judicial después de llamar a este método.
    Task<ITransaccion> IniciarRetiroCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    // Lanza RegistroConcurrenteException si un índice único rechaza el guardado.
    Task GuardarCambiosAsync(
        CancellationToken cancellationToken = default
    );

    // Descarta lo pendiente del contexto para reintentar con datos frescos.
    void DescartarCambios();

    Task<bool> TieneDerivadosActivosAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task<bool> ExistePrincipalAsync(
        IReadOnlyCollection<long> casoIds,
        long? expedienteIdExcluir = null,
        CancellationToken cancellationToken = default
    );
}
