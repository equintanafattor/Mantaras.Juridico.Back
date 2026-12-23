using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda.Services;

// Plazo propio de una aplicación de regla (por ejemplo, el de cada envío de cobro).
// Se calcula en el mismo sentido que la regla. Descripcion reemplaza la de la regla en la entrada.
public sealed record PlazoAplicacionRegla(
    int CantidadDias,
    TipoComputoPlazo TipoComputo,
    string? Descripcion
);
