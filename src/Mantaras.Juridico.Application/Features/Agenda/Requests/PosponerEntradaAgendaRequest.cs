namespace Mantaras.Juridico.Application.Features.Agenda.Requests;

// Nueva fecha de la entrada. Las horas se conservan; para cambiarlas se usa la edición.
public sealed class PosponerEntradaAgendaRequest
{
    public DateOnly? Fecha { get; set; }
}
