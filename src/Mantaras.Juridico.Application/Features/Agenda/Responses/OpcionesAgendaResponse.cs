using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda.Responses;

public class OpcionAgendaResponse
{
    public long Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public bool Activo { get; set; }
}

public sealed class OpcionTipoEntradaAgendaResponse : OpcionAgendaResponse
{
    public ClaseEntradaAgenda? ClasePredeterminada { get; set; }
}

public sealed class OpcionesAgendaResponse
{
    // Indica si la API acepta entradas con fechaInicio null.
    public bool PermiteSinFecha { get; set; }
    public IReadOnlyCollection<OpcionTipoEntradaAgendaResponse> TiposEntrada { get; set; } = Array.Empty<OpcionTipoEntradaAgendaResponse>();
    public IReadOnlyCollection<OpcionAgendaResponse> Responsables { get; set; } = Array.Empty<OpcionAgendaResponse>();
}
