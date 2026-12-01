using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda.Services;

// Único lugar que cambia el estado de una entrada: valida la transición y registra la
// auditoría. Lo usan Agenda y el retiro de cobro. No guarda, y no modifica los avisos:
// las consultas de pendientes excluyen los de entradas cerradas.
public static class CambioEstadoAgenda
{
    public static Error? Aplicar(
        EntradaAgenda entrada,
        EstadoEntradaAgenda estado,
        bool retiradaDeCobro,
        DateTime ahora,
        string usuario
    )
    {
        if (entrada.Estado == estado)
        {
            return null;
        }

        // Antes que la transición, para informar el motivo real.
        if (retiradaDeCobro && CriteriosAgenda.EstaAbierta(estado))
        {
            return AgendaErrors.SeguimientoRetiradoDeCobro;
        }

        if (!CriteriosAgenda.TransicionesPermitidas(entrada.Estado, retiradaDeCobro).Contains(estado))
        {
            return AgendaErrors.TransicionEstadoInvalida(entrada.Estado, estado);
        }

        entrada.Estado = estado;
        entrada.FechaModificacion = ahora;
        entrada.UsuarioModificacion = usuario;

        return null;
    }
}
