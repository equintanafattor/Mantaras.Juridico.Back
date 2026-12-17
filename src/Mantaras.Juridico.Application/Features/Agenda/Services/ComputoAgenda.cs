using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda.Services;

internal static class ComputoAgenda
{
    internal static async Task<int[]> ObtenerAniosSinCalendarioAsync(
        IAgendaRepository repository,
        DateOnly fechaBase,
        DateOnly fechaCalculada,
        CancellationToken cancellationToken
    )
    {
        var desde = Math.Min(fechaBase.Year, fechaCalculada.Year);
        var hasta = Math.Max(fechaBase.Year, fechaCalculada.Year);
        var cargados = await repository.ObtenerAniosConCalendarioAsync(
            desde,
            hasta,
            cancellationToken
        );

        return Enumerable.Range(desde, hasta - desde + 1).Except(cargados).ToArray();
    }

    internal static DateOnly CalcularFecha(
        DateOnly fechaBase,
        ReglaVencimiento regla,
        IReadOnlySet<DateOnly> diasInhabiles
    )
    {
        var paso = regla.SentidoCalculo == SentidoCalculoPlazo.Despues ? 1 : -1;

        if (regla.TipoComputo == TipoComputoPlazo.DiasCorridos)
        {
            return fechaBase.AddDays(paso * regla.CantidadDias);
        }

        var fecha = fechaBase;
        var diasComputados = 0;

        while (diasComputados < regla.CantidadDias)
        {
            fecha = fecha.AddDays(paso);

            if (
                fecha.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                || diasInhabiles.Contains(fecha)
            )
            {
                continue;
            }

            diasComputados++;
        }

        return fecha;
    }
}
