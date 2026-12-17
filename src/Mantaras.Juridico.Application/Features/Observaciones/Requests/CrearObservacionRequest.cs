namespace Mantaras.Juridico.Application.Features.Observaciones.Requests;

public sealed class CrearObservacionRequest
{
    public SeguimientoRequest? Seguimiento { get; set; }

    public string Texto { get; set; } = string.Empty;

    public DateOnly? FechaMovimiento { get; set; }
}

public sealed record VistaPreviaMovimientoRequest(DateOnly? FechaMovimiento, SeguimientoRequest? Seguimiento);

public sealed class SeguimientoRequest
{
    public Guid? ClaveIdempotencia { get; set; }
    public long TipoEntradaAgendaId { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public DateOnly? FechaExacta { get; set; }
    public DateOnly? FechaBase { get; set; }
    public int? DiasHabiles { get; set; }
    public DateOnly? FechaConfirmada { get; set; }
    public Agenda.Requests.CrearRecordatorioAgendaRequest? Aviso { get; set; }
}
