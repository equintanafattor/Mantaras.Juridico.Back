using Mantaras.Juridico.Domain.Common;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Domain.Entities;

public sealed class EnvioCobroExpediente : AuditableEntity
{
    public long EnvioCobroExpedienteId { get; set; }

    public long ExpedienteId { get; set; }

    public TipoDocumentoCobro TipoDocumento { get; set; }

    public DateOnly FechaEnvio { get; set; }

    public long AgendaGeneracionReglaId { get; set; }

    // Retiro del seguimiento de cobro (UTC). Null: sigue en cobro. No indica que se haya cobrado.
    // El envío retirado sigue Activo: así volver a guardar el judicial no genera otro seguimiento.
    public DateTime? FechaRetiro { get; set; }

    public string? UsuarioRetiro { get; set; }

    public Expediente Expediente { get; set; } = null!;

    public AgendaGeneracionRegla AgendaGeneracionRegla { get; set; } = null!;
}
