using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Expedientes.Responses;

public sealed class ExpedienteDetalleResponse
{
    public long ExpedienteId { get; set; }

    public IReadOnlyCollection<CasoExpedienteResponse> Casos { get; set; } =
        Array.Empty<CasoExpedienteResponse>();

    public long? ExpedientePadreId { get; set; }

    public TipoExpediente TipoExpediente { get; set; }

    public string? NumeroExpediente { get; set; }

    public string Caratula { get; set; } = string.Empty;

    public long? JuzgadoId { get; set; }

    public string? JuzgadoNombre { get; set; }

    public bool? JuzgadoActivo { get; set; }

    public DateOnly? FechaInicio { get; set; }

    public string? EstadoLegal { get; set; }

    public string? TipoTramite { get; set; }

    // Compatibilidad: ver ExpedienteResponse.EnvioCobro.
    public EnvioCobroResponse? EnvioCobro { get; set; }

    // Todos los envíos del judicial, de todos sus administrativos (ver CasoId de cada uno) y en
    // todos los estados, del más reciente al más antiguo.
    public IReadOnlyCollection<EnvioCobroResponse> EnviosCobro { get; set; } =
        Array.Empty<EnvioCobroResponse>();

    public bool EnCobro { get; set; }

    public ExpedienteRelacionadoResponse? ExpedientePadre { get; set; }

    public IReadOnlyCollection<ExpedienteRelacionadoResponse> ExpedientesDerivados { get; set; } =
        Array.Empty<ExpedienteRelacionadoResponse>();

    public DateTime FechaCreacion { get; set; }

    public DateTime? FechaModificacion { get; set; }

    public bool Activo { get; set; }
}
