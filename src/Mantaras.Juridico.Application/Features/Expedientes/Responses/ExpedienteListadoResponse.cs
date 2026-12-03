namespace Mantaras.Juridico.Application.Features.Expedientes.Responses;

// Ítem de GET /api/expedientes: el judicial más sus clientes, para identificarlo en
// selectores. Mismo criterio que el listado de cobro (ver ClientesExpedienteCobro).
public sealed class ExpedienteListadoResponse : ExpedienteResponse
{
    // Clientes distintos de todos los casos del judicial, incluidos los dados de baja.
    // Nunca null: [] si no hay casos o clientes.
    public IReadOnlyCollection<ClienteExpedienteCobroResponse> Clientes { get; set; } =
        Array.Empty<ClienteExpedienteCobroResponse>();

    // null si no hay un principal inequívoco: no se elige uno.
    public long? ClientePrincipalId { get; set; }
}
