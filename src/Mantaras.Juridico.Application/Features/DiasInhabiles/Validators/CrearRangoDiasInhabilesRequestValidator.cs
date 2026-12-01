using FluentValidation;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Requests;

namespace Mantaras.Juridico.Application.Features.DiasInhabiles.Validators;

public sealed class CrearRangoDiasInhabilesRequestValidator
    : AbstractValidator<CrearRangoDiasInhabilesRequest>
{
    // Contando ambas fechas: admite un año completo, también bisiesto. Evita que
    // un año mal escrito genere miles de registros.
    public const int MaximoDias = 366;

    public CrearRangoDiasInhabilesRequestValidator()
    {
        RuleFor(x => x.FechaDesde)
            .Must(EsFechaValida)
            .WithMessage("Ingresá una fecha desde válida.");

        RuleFor(x => x.FechaHasta)
            .Must(EsFechaValida)
            .WithMessage("Ingresá una fecha hasta válida.");

        When(x => EsFechaValida(x.FechaDesde) && EsFechaValida(x.FechaHasta), () =>
        {
            RuleFor(x => x.FechaHasta)
                .Cascade(CascadeMode.Stop)
                .Must((request, hasta) => request.FechaDesde <= hasta)
                .WithMessage("La fecha desde no puede ser posterior a la fecha hasta.")
                .Must((request, hasta) =>
                    hasta!.Value.DayNumber - request.FechaDesde!.Value.DayNumber < MaximoDias
                )
                .WithMessage($"El rango no puede superar los {MaximoDias} días, contando ambas fechas.");
        });

        RuleFor(x => x.Descripcion)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("La descripción es obligatoria.")
            .Must(texto => texto!.Trim().Length <= 300)
            .WithMessage("La descripción no puede superar los 300 caracteres.");
    }

    private static bool EsFechaValida(DateOnly? fecha) =>
        fecha.HasValue && fecha.Value != default;
}
