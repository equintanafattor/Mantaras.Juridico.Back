namespace Mantaras.Juridico.Application.Features.DiasInhabiles.Requests;

// Ambas fechas incluidas. Son anulables para distinguir un dato faltante.
public sealed class CrearRangoDiasInhabilesRequest
{
    public DateOnly? FechaDesde { get; set; }

    public DateOnly? FechaHasta { get; set; }

    public string? Descripcion { get; set; }
}
