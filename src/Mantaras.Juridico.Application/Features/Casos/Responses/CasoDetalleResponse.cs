namespace Mantaras.Juridico.Application.Features.Casos.Responses;

public sealed class CasoDetalleResponse
{
    public long CasoId { get; set; }

    public string Titulo { get; set; } = string.Empty;

    public string FaseInterna { get; set; } = string.Empty;

    public string? TipoTramite { get; set; }

    public string? NumeroExpedienteAnses { get; set; }

    public string? NumeroBeneficio { get; set; }

    public long? TipoBeneficioId { get; set; }

    public string? TipoBeneficioNombre { get; set; }

    public bool? TipoBeneficioActivo { get; set; }

    public long? TipoExpedienteAdministrativoId { get; set; }

    public string? TipoExpedienteAdministrativoNombre { get; set; }

    public bool? TipoExpedienteAdministrativoActivo { get; set; }

    // Tipo SENTENCIA JUDICIAL (por código, no por nombre): admite envíos de cobro.
    public bool EsSentenciaJudicial { get; set; }

    public IReadOnlyCollection<CasoClienteResponse> Clientes { get; set; } =
        Array.Empty<CasoClienteResponse>();

    public IReadOnlyCollection<ExpedienteCasoDetalleResponse> Expedientes { get; set; } =
        Array.Empty<ExpedienteCasoDetalleResponse>();

    public DateTime FechaCreacion { get; set; }

    public DateTime? FechaModificacion { get; set; }

    public bool Activo { get; set; }
}
