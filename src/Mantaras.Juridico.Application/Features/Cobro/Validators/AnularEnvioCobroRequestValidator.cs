using FluentValidation;
using Mantaras.Juridico.Application.Features.Cobro.Requests;

namespace Mantaras.Juridico.Application.Features.Cobro.Validators;

public sealed class AnularEnvioCobroRequestValidator : AbstractValidator<AnularEnvioCobroRequest>
{
    public AnularEnvioCobroRequestValidator()
    {
        RuleFor(x => x.Motivo)
            .MaximumLength(500)
            .WithMessage("El motivo no puede superar los 500 caracteres.");
    }
}
