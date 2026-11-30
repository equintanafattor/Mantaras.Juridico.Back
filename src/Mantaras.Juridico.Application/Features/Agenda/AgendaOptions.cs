namespace Mantaras.Juridico.Application.Features.Agenda;

public sealed class AgendaOptions
{
    public const string SectionName = "Agenda";

    // Apagado hasta que el front publicado acepte fechaInicio null en las respuestas.
    // Apagarlo después de usarlo no oculta las entradas sin fecha que ya existan.
    public bool PermitirSinFecha { get; set; }
}
