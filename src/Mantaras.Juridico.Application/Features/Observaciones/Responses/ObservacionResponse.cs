namespace Mantaras.Juridico.Application.Features.Observaciones.Responses;

public sealed class ObservacionResponse
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SeguimientoResponse? Seguimiento { get; set; }

    public long ObservacionId { get; set; }

    public string Texto { get; set; } = string.Empty;

    public DateOnly? FechaMovimiento { get; set; }

    public DateTime FechaCreacion { get; set; }

    public string UsuarioCreacion { get; set; } = string.Empty;
}
public sealed record SeguimientoResponse(
    long? EntradaAgendaId,
    DateOnly FechaCalculada,
    int AvisosAutomaticos,
    bool AvisoManualCreado,
    IReadOnlyCollection<DiasInhabiles.Responses.AdvertenciaCalendarioResponse> Advertencias,
    IReadOnlyCollection<string> AdvertenciasFechas);
