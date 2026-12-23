using Mantaras.Juridico.Application.Common.Pagination;

namespace Mantaras.Juridico.Application.Features.Cobro.Requests;

public sealed class BuscarCobroRequest : PagedRequest
{
    public string? Busqueda { get; set; }

    // Excluye los administrativos dados de baja.
    public bool SoloActivos { get; set; } = true;

    // true: solo los administrativos con algún envío vigente vencido. false: los demás. null: todos.
    public bool? SeguimientoVencido { get; set; }

    // false: solo envíos vigentes. true: también anulados y retirados, y los administrativos
    // que solo tienen envíos históricos.
    public bool IncluirHistoricos { get; set; }
}
