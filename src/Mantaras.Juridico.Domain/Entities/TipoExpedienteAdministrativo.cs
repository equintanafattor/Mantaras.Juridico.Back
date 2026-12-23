using Mantaras.Juridico.Domain.Common;

namespace Mantaras.Juridico.Domain.Entities;

public class TipoExpedienteAdministrativo : AuditableEntity
{
    // Tipo de los administrativos de cobro. Se identifica por Codigo, no por nombre ni id:
    // el nombre se puede editar desde el catálogo.
    public const string CodigoSentenciaJudicial = "SENTENCIA_JUDICIAL";

    public long TipoExpedienteAdministrativoId { get; set; }

    // Solo los tipos que usa el sistema tienen código. No se edita desde el catálogo.
    public string? Codigo { get; set; }

    public string Nombre { get; set; } = string.Empty;

    public ICollection<Caso> Casos { get; set; } = new List<Caso>();
}
