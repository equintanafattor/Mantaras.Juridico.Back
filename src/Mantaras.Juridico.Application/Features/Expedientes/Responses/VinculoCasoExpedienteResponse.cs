namespace Mantaras.Juridico.Application.Features.Expedientes.Responses;

public sealed class VinculoCasoExpedienteResponse
{
    public long CasoId { get; set; }

    public long ExpedienteId { get; set; }

    // false cuando el vínculo ya existía: no se modificó nada.
    public bool Creado { get; set; }

    public ExpedienteResponse Expediente { get; set; } = null!;
}
