using Mantaras.Juridico.Domain.Entities;

namespace Mantaras.Juridico.Application.Common.Interfaces;

public interface ICobroRepository
{
    // El tipo con código SENTENCIA_JUDICIAL, activo o no. Null si no existe.
    Task<TipoExpedienteAdministrativo?> ObtenerTipoSentenciaAsync(
        CancellationToken cancellationToken = default
    );

    // El judicial con sus administrativos (tipo y clientes). Sin seguimiento de cambios.
    Task<Expediente?> ObtenerJudicialConAdministrativosAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    // Abre una transacción y bloquea el judicial: serializa las altas de administrativo de cobro.
    Task<ITransaccion> IniciarAltaAdministrativoAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    // Un administrativo activo SENTENCIA JUDICIAL vinculado al judicial (el de menor id), o null.
    Task<long?> ObtenerAdministrativoCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task AgregarVinculoAsync(
        long casoId,
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    // Abre una transacción y bloquea el administrativo: serializa los registros de envío.
    Task<ITransaccion> IniciarRegistroEnvioAsync(
        long casoId,
        CancellationToken cancellationToken = default
    );

    // El administrativo con su tipo y sus judiciales vinculados.
    Task<Caso?> ObtenerAdministrativoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    );

    Task<EnvioCobroExpediente?> ObtenerEnvioPorClaveAsync(
        long casoId,
        string claveSolicitud,
        CancellationToken cancellationToken = default
    );

    Task AgregarEnvioAsync(
        EnvioCobroExpediente envio,
        CancellationToken cancellationToken = default
    );

    // Abre una transacción y bloquea, en este orden, el envío y la entrada de su seguimiento.
    Task<ITransaccion> IniciarAnulacionAsync(
        long envioCobroExpedienteId,
        CancellationToken cancellationToken = default
    );

    // El envío con su generación y su entrada de Agenda.
    Task<EnvioCobroExpediente?> ObtenerEnvioAsync(
        long envioCobroExpedienteId,
        CancellationToken cancellationToken = default
    );

    // Todos los envíos del administrativo (con su seguimiento), sin seguimiento de cambios.
    Task<IReadOnlyCollection<EnvioCobroExpediente>> ListarEnviosDeAdministrativoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    );

    // Página del listado de cobro, con todo lo que necesita cada fila. Ver CobroRepository.
    Task<(IReadOnlyCollection<Caso> Casos, int Total)> BuscarAsync(
        string? busqueda,
        bool soloActivos,
        bool? seguimientoVencido,
        bool incluirHistoricos,
        DateOnly fechaActual,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    );

    Task<bool> ExisteAdministrativoAsync(long casoId, CancellationToken cancellationToken = default);

    // Lanza RegistroConcurrenteException si un índice único rechaza el guardado.
    Task GuardarCambiosAsync(CancellationToken cancellationToken = default);

    void DescartarCambios();
}
