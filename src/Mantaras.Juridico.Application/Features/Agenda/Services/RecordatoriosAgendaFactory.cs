using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda.Services;

internal static class RecordatoriosAgendaFactory
{
    private static readonly TimeOnly HoraPredeterminada = new(9, 0);

    public static void AgregarPredeterminadosDeTipo(
        EntradaAgenda entrada,
        IEnumerable<RecordatorioPredeterminadoTipoAgenda> configuraciones,
        DateTime fechaCreacion,
        string usuario
    )
    {
        Agregar(
            entrada,
            configuraciones
                .Where(x => x.Activo)
                .Select(x => (
                    x.BaseCalculo,
                    x.MinutosAnticipacion,
                    OrigenRecordatorioAgenda.Categoria,
                    (long?)x.TipoEntradaAgendaId,
                    (long?)null
                )),
            fechaCreacion,
            usuario
        );
    }

    public static void AgregarPredeterminadosDeRegla(
        EntradaAgenda entrada,
        IEnumerable<RecordatorioPredeterminadoReglaVencimiento> configuraciones,
        DateTime fechaCreacion,
        string usuario
    )
    {
        Agregar(
            entrada,
            configuraciones
                .Where(x => x.Activo)
                .Select(x => (
                    x.BaseCalculo,
                    x.MinutosAnticipacion,
                    OrigenRecordatorioAgenda.Regla,
                    (long?)null,
                    (long?)x.ReglaVencimientoId
                )),
            fechaCreacion,
            usuario
        );
    }

    // Si dos configuraciones dan la misma fecha programada se guarda una sola:
    // la primera agregada conserva su origen (la categoría se agrega antes que la regla).
    public static void AgregarManual(EntradaAgenda entrada, Requests.CrearRecordatorioAgendaRequest aviso) =>
        Agregar(entrada, [(aviso.BaseCalculo, aviso.MinutosAnticipacion,
            OrigenRecordatorioAgenda.Manual, null, null)], entrada.FechaCreacion, entrada.UsuarioCreacion!);

    private static void Agregar(
        EntradaAgenda entrada,
        IEnumerable<(
            BaseCalculoRecordatorioAgenda BaseCalculo,
            int MinutosAnticipacion,
            OrigenRecordatorioAgenda Origen,
            long? TipoEntradaAgendaOrigenId,
            long? ReglaVencimientoOrigenId
        )> configuraciones,
        DateTime fechaCreacion,
        string usuario
    )
    {
        var fechasExistentes = entrada.Recordatorios
            .Where(x => x.Activo)
            .Select(x => x.FechaProgramadaUtc)
            .ToHashSet();

        foreach (var configuracion in configuraciones)
        {
            var fechaBaseLocal = ObtenerFechaBaseLocal(
                entrada,
                configuracion.BaseCalculo
            );

            if (!fechaBaseLocal.HasValue)
            {
                continue;
            }

            var zonaHoraria = TimeZoneInfo.FindSystemTimeZoneById(
                entrada.ZonaHoraria
            );
            var fechaBaseUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(
                    fechaBaseLocal.Value,
                    DateTimeKind.Unspecified
                ),
                zonaHoraria
            );
            var fechaProgramadaUtc = fechaBaseUtc.AddMinutes(
                -configuracion.MinutosAnticipacion
            );

            if (!fechasExistentes.Add(fechaProgramadaUtc))
            {
                continue;
            }

            entrada.Recordatorios.Add(
                new RecordatorioAgenda
                {
                    Canal = CanalRecordatorioAgenda.Interno,
                    FechaProgramadaUtc = fechaProgramadaUtc,
                    Atendido = false,
                    Origen = configuracion.Origen,
                    TipoEntradaAgendaOrigenId = configuracion.TipoEntradaAgendaOrigenId,
                    ReglaVencimientoOrigenId = configuracion.ReglaVencimientoOrigenId,
                    FechaCreacion = fechaCreacion,
                    UsuarioCreacion = usuario,
                    Activo = true,
                }
            );
        }
    }

    private static DateTime? ObtenerFechaBaseLocal(
        EntradaAgenda entrada,
        BaseCalculoRecordatorioAgenda baseCalculo
    )
    {
        return baseCalculo switch
        {
            BaseCalculoRecordatorioAgenda.Inicio when
                entrada.FechaInicio.HasValue =>
                    entrada.FechaInicio.Value.ToDateTime(
                        entrada.HoraInicio ?? HoraPredeterminada
                    ),
            BaseCalculoRecordatorioAgenda.Vencimiento when
                entrada.FechaVencimiento.HasValue =>
                    entrada.FechaVencimiento.Value.ToDateTime(
                        entrada.HoraVencimiento ?? HoraPredeterminada
                    ),
            _ => null,
        };
    }
}
