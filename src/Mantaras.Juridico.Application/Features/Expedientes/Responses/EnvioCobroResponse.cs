using Mantaras.Juridico.Application.Features.DiasInhabiles.Responses;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Expedientes.Responses;

// Un envío de cobro con su seguimiento. Misma forma en el listado de cobro, el detalle
// del judicial, el historial del administrativo y las respuestas de registrar y anular.
public sealed class EnvioCobroResponse
{
    public long EnvioCobroExpedienteId { get; set; }

    // Administrativo al que pertenece el envío.
    public long CasoId { get; set; }

    public long ExpedienteId { get; set; }

    public TipoDocumentoCobro TipoDocumento { get; set; }

    public DateOnly FechaEnvio { get; set; }

    // Null: envío anterior a cobro por administrativo («Plazo no registrado»).
    // Su fecha de Agenda se conserva tal cual y no se recalcula.
    public PlazoCobroResponse? Plazo { get; set; }

    public EstadoEnvioCobro Estado { get; set; }

    public long AgendaGeneracionReglaId { get; set; }

    public long ReglaVencimientoId { get; set; }

    public long EntradaAgendaId { get; set; }

    // Vencimiento guardado en la entrada. null: falta, y lo tiene que definir el estudio.
    public DateOnly? FechaVencimiento { get; set; }

    // Igual a FechaVencimiento. Si falta, es una fecha de respaldo (fin o inicio de la
    // entrada) y no un vencimiento confirmado. Los días y SeguimientoVencido usan esta fecha.
    public DateOnly FechaSeguimiento { get; set; }

    public EstadoEntradaAgenda EstadoSeguimiento { get; set; }

    // Días corridos desde hoy hasta FechaSeguimiento. Negativo si ya pasó. El plazo del envío
    // (corridos o judiciales) se usa para calcular FechaSeguimiento, no para este contador.
    public int DiasParaSeguimiento { get; set; }

    // true solo si el envío está vigente, el seguimiento sigue abierto (no Completada/Cancelada)
    // y FechaSeguimiento ya pasó.
    public bool SeguimientoVencido { get; set; }

    // Años del plazo en días judiciales sin calendario de feriados importado al calcular.
    public IReadOnlyCollection<AdvertenciaCalendarioResponse> Advertencias { get; set; } =
        Array.Empty<AdvertenciaCalendarioResponse>();

    public DateTime FechaRegistro { get; set; }

    public string? UsuarioRegistro { get; set; }

    // Histórico de "Quitar de cobro". No depende de EstadoSeguimiento ni indica que se haya cobrado.
    public bool Retirado { get; set; }

    // UTC. Null si no está retirado.
    public DateTime? FechaRetiro { get; set; }

    public string? UsuarioRetiro { get; set; }

    public bool Anulado { get; set; }

    // UTC. Null si no está anulado.
    public DateTime? FechaAnulacion { get; set; }

    public string? UsuarioAnulacion { get; set; }

    public string? MotivoAnulacion { get; set; }
}

public sealed class PlazoCobroResponse
{
    public int Cantidad { get; set; }

    public TipoDiasPlazoCobro TipoDias { get; set; }

    // Texto listo para mostrar: «120 días judiciales», «1 día corrido».
    public string Descripcion { get; set; } = string.Empty;
}
