namespace Mantaras.Juridico.Application.Features.Agenda.Responses;

// Fecha que cambia al posponer.
public enum CampoPospuestoAgenda
{
    FechaVencimiento = 1,
    FechaInicio = 2,
    // La entrada no tenía fecha: recibe la fecha de inicio y los avisos de su categoría.
    SinFecha = 3,
}

// GET /api/agenda/{id}/posponer/vista-previa: cómo quedaría la entrada, sin guardar nada.
public sealed class PosponerVistaPreviaResponse
{
    public DateOnly Fecha { get; set; }

    public CampoPospuestoAgenda Campo { get; set; }

    public DateOnly? FechaInicio { get; set; }

    public DateOnly? FechaFin { get; set; }

    public DateOnly? FechaVencimiento { get; set; }

    // Avisos activos no vistos que se desplazan.
    public int AvisosAMover { get; set; }

    // Avisos predeterminados de la categoría que se crean (solo si la entrada no tenía fecha).
    public int AvisosACrear { get; set; }

    // De los movidos y los creados, cuántos quedan con fecha programada ya pasada.
    public int AvisosEnElPasado { get; set; }

    // Avisos activos ya vistos: no cambian.
    public int AvisosVistosSinCambios { get; set; }
}
