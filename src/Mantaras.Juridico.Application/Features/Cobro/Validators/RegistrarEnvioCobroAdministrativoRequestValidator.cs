using FluentValidation;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Cobro.Requests;

namespace Mantaras.Juridico.Application.Features.Cobro.Validators;

public sealed class RegistrarEnvioCobroAdministrativoRequestValidator
    : AbstractValidator<RegistrarEnvioCobroAdministrativoRequest>
{
    public const int PlazoMaximo = 3650;

    public RegistrarEnvioCobroAdministrativoRequestValidator()
    {
        RuleFor(x => x.ExpedienteId)
            .GreaterThan(0L)
            .WithMessage("Indicá el expediente judicial del envío.");

        RuleFor(x => x.TipoDocumento)
            .IsInEnum()
            .WithMessage("El tipo de documento de cobro informado no es válido.");

        RuleFor(x => x.FechaEnvio)
            .NotEmpty()
            .WithMessage("La fecha de envío es obligatoria.")
            .Must(fecha => fecha <= CriteriosAgenda.Hoy())
            .WithMessage("La fecha de envío no puede ser posterior a la fecha actual.");

        RuleFor(x => x.PlazoCantidad)
            .InclusiveBetween(1, PlazoMaximo)
            .WithMessage($"El plazo tiene que ser de 1 a {PlazoMaximo} días.");

        RuleFor(x => x.TipoDias)
            .IsInEnum()
            .WithMessage("El tipo de días del plazo tiene que ser Corridos o Judiciales.");

        RuleFor(x => x.ClaveSolicitud)
            .NotEmpty()
            .WithMessage("La clave de solicitud es obligatoria.")
            .MaximumLength(100)
            .WithMessage("La clave de solicitud no puede superar los 100 caracteres.");
    }
}
