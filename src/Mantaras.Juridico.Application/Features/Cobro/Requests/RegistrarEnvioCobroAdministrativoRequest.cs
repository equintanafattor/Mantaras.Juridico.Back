using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Cobro.Requests;

public sealed class RegistrarEnvioCobroAdministrativoRequest
{
    public long ExpedienteId { get; set; }

    public TipoDocumentoCobro TipoDocumento { get; set; }

    public DateOnly FechaEnvio { get; set; }

    public int PlazoCantidad { get; set; }

    public TipoDiasPlazoCobro TipoDias { get; set; }

    // Generada por el cliente (por ejemplo, un UUID) para cada envío que el usuario confirma.
    // Repetir la solicitud con la misma clave devuelve el envío ya registrado.
    public string ClaveSolicitud { get; set; } = string.Empty;
}
