using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Expedientes.Responses;

// No sellada: el listado devuelve ExpedienteListadoResponse, que agrega los clientes.
public class ExpedienteResponse
{
    public long ExpedienteId { get; set; }

    public IReadOnlyCollection<CasoExpedienteResponse> Casos { get; set; } =
        Array.Empty<CasoExpedienteResponse>();

    public long? ExpedientePadreId { get; set; }

    public TipoExpediente TipoExpediente { get; set; }

    public string? NumeroExpediente { get; set; }

    public string Caratula { get; set; } = string.Empty;

    public long? JuzgadoId { get; set; }

    public string? JuzgadoNombre { get; set; }

    public bool? JuzgadoActivo { get; set; }

    public DateOnly? FechaInicio { get; set; }

    public string? EstadoLegal { get; set; }

    public string? TipoTramite { get; set; }

    // Compatibilidad: el envío vigente más reciente o, si no hay, el más reciente de cualquier
    // estado. Null si el judicial no tiene envíos. Ver EnviosCobro en el detalle.
    public EnvioCobroResponse? EnvioCobro { get; set; }

    // Tiene algún envío de cobro vigente (no anulado ni retirado), de cualquier administrativo.
    public bool EnCobro { get; set; }

    public DateTime FechaCreacion { get; set; }

    public DateTime? FechaModificacion { get; set; }

    public bool Activo { get; set; }
}
