using FluentValidation;
using Mantaras.Juridico.Application.Features.Agenda.Requests;

namespace Mantaras.Juridico.Application.Features.Agenda.Validators;

public sealed class PosponerEntradaAgendaRequestValidator
    : AbstractValidator<PosponerEntradaAgendaRequest>
{
    public PosponerEntradaAgendaRequestValidator()
    {
        RuleFor(x => x.Fecha)
            .Must(fecha => fecha.HasValue && fecha.Value != default)
            .WithMessage("La nueva fecha es obligatoria.");
    }
}
