using Mantaras.Juridico.Application.Common.Pagination;

namespace Mantaras.Juridico.Application.Features.Expedientes.Requests;

public sealed class BuscarExpedientesCobroRequest : PagedRequest
{
    public string? Busqueda { get; set; }

    public bool SoloActivos { get; set; } = true;

    public bool? SeguimientoVencido { get; set; }

    // false: excluye los judiciales retirados del seguimiento. true: los suma al resultado.
    public bool IncluirRetirados { get; set; }
}
