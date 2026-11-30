using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda.Requests;

public sealed class BuscarAgendaRequest : PagedRequest
{
    public DateOnly? Desde { get; set; }

    public DateOnly? Hasta { get; set; }

    public long? TipoEntradaAgendaId { get; set; }

    public EstadoEntradaAgenda? Estado { get; set; }

    public long? ResponsableId { get; set; }

    public long? ClienteId { get; set; }

    public long? CasoId { get; set; }

    public long? ExpedienteId { get; set; }

    public string? Busqueda { get; set; }

    public bool IncluirVencimientos { get; set; }

    // Con Desde o Hasta, suma las entradas sin fecha (los demás filtros se siguen aplicando).
    // Sin filtro de fechas ya están incluidas.
    public bool IncluirSinFecha { get; set; }

    public bool SoloActivos { get; set; } = true;

    // true: solo Pendiente, EnCurso y Pospuesta. Se combina con Estado si se informa.
    public bool SoloAbiertas { get; set; }

    public OrdenAgenda Orden { get; set; } = OrdenAgenda.Inicio;
}

public enum OrdenAgenda
{
    // En ambos órdenes, las entradas sin fecha van al final.

    // FechaInicio, HoraInicio, id (comportamiento original).
    Inicio = 1,

    // FechaVencimiento ?? FechaFin ?? FechaInicio, su hora, prioridad (Urgente primero), id.
    Referencia = 2,
}
