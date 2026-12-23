using Mantaras.Juridico.Domain.Common;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Domain.Entities;

// Envío de una cédula u oficio de cobro, en un judicial, dentro de un administrativo de cobro.
// Cada envío tiene su propio seguimiento en Agenda (AgendaGeneracionRegla → EntradaAgenda).
//
// Estados (excluyentes, ver CK_EnviosCobroExpedientes_AnuladoORetirado):
//   Vigente:  sin FechaAnulacion ni FechaRetiro.
//   Anulado:  FechaAnulacion. El envío no vale; se conserva como historial.
//   Retirado: FechaRetiro. Histórico de "Quitar de cobro" (antes de cobro por administrativo).
// Ningún estado vuelve a Vigente: para seguir, se registra un envío nuevo.
public sealed class EnvioCobroExpediente : AuditableEntity
{
    public long EnvioCobroExpedienteId { get; set; }

    // Administrativo al que pertenece el envío. Un judicial puede compartirse entre
    // administrativos: el envío se muestra solo en este.
    public long CasoId { get; set; }

    public long ExpedienteId { get; set; }

    public TipoDocumentoCobro TipoDocumento { get; set; }

    public DateOnly FechaEnvio { get; set; }

    // Plazo del seguimiento, contado desde FechaEnvio. Null en los envíos anteriores a
    // cobro por administrativo: «Plazo no registrado» (su fecha de Agenda no se recalcula).
    public int? PlazoCantidad { get; set; }

    public TipoDiasPlazoCobro? PlazoTipoDias { get; set; }

    // Clave que genera el cliente para que un reintento no duplique el envío.
    // Null en los envíos anteriores a cobro por administrativo.
    public string? ClaveSolicitud { get; set; }

    public long AgendaGeneracionReglaId { get; set; }

    // Retiro del seguimiento de cobro (UTC). No indica que se haya cobrado. Ya no se registran
    // retiros nuevos: se conservan los históricos, que siguen bloqueando reabrir su seguimiento.
    public DateTime? FechaRetiro { get; set; }

    public string? UsuarioRetiro { get; set; }

    // Anulación (UTC). El envío y su seguimiento se conservan; la entrada se cancela si estaba abierta.
    public DateTime? FechaAnulacion { get; set; }

    public string? UsuarioAnulacion { get; set; }

    public string? MotivoAnulacion { get; set; }

    public Caso Caso { get; set; } = null!;

    public Expediente Expediente { get; set; } = null!;

    public AgendaGeneracionRegla AgendaGeneracionRegla { get; set; } = null!;

    public bool Vigente => FechaAnulacion is null && FechaRetiro is null;

    public EstadoEnvioCobro Estado => FechaAnulacion is not null
        ? EstadoEnvioCobro.Anulado
        : FechaRetiro is not null
            ? EstadoEnvioCobro.Retirado
            : EstadoEnvioCobro.Vigente;
}
