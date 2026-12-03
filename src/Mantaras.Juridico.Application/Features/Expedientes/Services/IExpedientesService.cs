using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;

namespace Mantaras.Juridico.Application.Features.Expedientes.Services;

public interface IExpedientesService
{
    Task<Result<ExpedienteResponse>> CrearAsync(
        CrearExpedienteRequest request,
        CancellationToken cancellationToken = default
    );

    Task<Result<ExpedienteDetalleResponse>> ObtenerPorIdAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task<PagedResponse<ExpedienteListadoResponse>> BuscarAsync(
        BuscarExpedientesRequest request,
        CancellationToken cancellationToken = default
    );

    Task<Result<ExpedienteResponse>> ActualizarAsync(
        long expedienteId,
        ActualizarExpedienteRequest request,
        CancellationToken cancellationToken = default
    );

    // Agrega un administrativo al judicial sin tocar sus otros vínculos ni sus datos.
    // Repetirlo no duplica el vínculo: devuelve Creado = false.
    Task<Result<VinculoCasoExpedienteResponse>> VincularCasoAsync(
        long casoId,
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task<Result<bool>> DarDeBajaAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task<Result<bool>> RestaurarAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    // Retira el judicial del seguimiento de cobro y cancela su entrada de Agenda si está abierta.
    // Repetirlo devuelve el retiro original sin cambiar nada.
    Task<Result<EnvioCobroResponse>> QuitarDeCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    );

    Task<PagedResponse<ExpedienteCobroResponse>> BuscarCobroAsync(
        BuscarExpedientesCobroRequest request,
        CancellationToken cancellationToken = default
    );
}
