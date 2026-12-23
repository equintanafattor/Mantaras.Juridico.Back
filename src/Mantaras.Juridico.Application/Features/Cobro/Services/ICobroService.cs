using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Casos.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;

namespace Mantaras.Juridico.Application.Features.Cobro.Services;

public interface ICobroService
{
    Task<Result<BorradorAdministrativoCobroResponse>> ObtenerBorradorAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    // Crea el administrativo SENTENCIA JUDICIAL y lo vincula al judicial, en una transacción.
    Task<Result<AdministrativoCobroCreadoResponse>> CrearAdministrativoAsync(
        long expedienteId,
        CrearCasoRequest request,
        CancellationToken cancellationToken = default
    );

    // Creado false: la claveSolicitud ya estaba registrada con los mismos datos.
    Task<Result<(EnvioCobroResponse Envio, bool Creado)>> RegistrarEnvioAsync(
        long casoId,
        RegistrarEnvioCobroAdministrativoRequest request,
        CancellationToken cancellationToken = default
    );

    // Anula el envío y cancela su seguimiento si está abierto. Repetirlo devuelve la anulación original.
    Task<Result<EnvioCobroResponse>> AnularEnvioAsync(
        long envioCobroExpedienteId,
        AnularEnvioCobroRequest request,
        CancellationToken cancellationToken = default
    );

    Task<Result<IReadOnlyCollection<EnvioCobroResponse>>> ListarEnviosDeAdministrativoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    );

    Task<PagedResponse<AdministrativoCobroResponse>> BuscarAsync(
        BuscarCobroRequest request,
        CancellationToken cancellationToken = default
    );
}
