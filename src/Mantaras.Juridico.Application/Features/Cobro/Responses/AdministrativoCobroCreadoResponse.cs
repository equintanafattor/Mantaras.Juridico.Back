using Mantaras.Juridico.Application.Features.Casos.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;

namespace Mantaras.Juridico.Application.Features.Cobro.Responses;

public sealed class AdministrativoCobroCreadoResponse
{
    public long CasoId { get; set; }

    public CasoResponse Caso { get; set; } = null!;

    // El judicial ya vinculado al administrativo nuevo.
    public ExpedienteDetalleResponse Expediente { get; set; } = null!;
}
