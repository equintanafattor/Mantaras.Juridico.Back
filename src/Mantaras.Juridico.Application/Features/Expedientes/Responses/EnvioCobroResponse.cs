using Mantaras.Juridico.Application.Features.DiasInhabiles.Responses;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Expedientes.Responses;

public sealed class EnvioCobroResponse
{
    public long EnvioCobroExpedienteId { get; set; }

    public TipoDocumentoCobro TipoDocumento { get; set; }

    public DateOnly FechaEnvio { get; set; }

    public long AgendaGeneracionReglaId { get; set; }

    public long ReglaVencimientoId { get; set; }

    public long EntradaAgendaId { get; set; }

    // Vencimiento guardado en la entrada. null: falta, y lo tiene que definir el estudio.
    public DateOnly? FechaVencimiento { get; set; }

    // Igual a FechaVencimiento. Si falta, es una fecha de respaldo (fin o inicio de la
    // entrada) y no un vencimiento confirmado. Los días y SeguimientoVencido usan esta fecha.
    public DateOnly FechaSeguimiento { get; set; }

    public EstadoEntradaAgenda EstadoSeguimiento { get; set; }

    // Días corridos (no hábiles) desde hoy hasta FechaSeguimiento. Negativo si ya pasó.
    // Los 120 días hábiles se usan para calcular FechaSeguimiento, no para este contador.
    public int DiasParaSeguimiento { get; set; }

    // true solo si el seguimiento sigue abierto (no Completada/Cancelada) y FechaSeguimiento ya pasó.
    public bool SeguimientoVencido { get; set; }

    // Años de los 120 días hábiles sin calendario de feriados importado al calcular.
    public IReadOnlyCollection<AdvertenciaCalendarioResponse> Advertencias { get; set; } =
        Array.Empty<AdvertenciaCalendarioResponse>();

    public DateTime FechaRegistro { get; set; }

    public string? UsuarioRegistro { get; set; }

    // Retirado del seguimiento de cobro. No depende de EstadoSeguimiento ni indica que se haya cobrado.
    public bool Retirado { get; set; }

    // Primer retiro, en UTC. Null si no está retirado.
    public DateTime? FechaRetiro { get; set; }

    public string? UsuarioRetiro { get; set; }
}
