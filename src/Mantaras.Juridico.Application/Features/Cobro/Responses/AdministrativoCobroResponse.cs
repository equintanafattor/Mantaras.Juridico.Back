using Mantaras.Juridico.Application.Features.Expedientes.Responses;

namespace Mantaras.Juridico.Application.Features.Cobro.Responses;

// Una fila del listado de cobro: un administrativo con sus judiciales y los envíos que le pertenecen.
public sealed class AdministrativoCobroResponse
{
    public long CasoId { get; set; }

    public string Titulo { get; set; } = string.Empty;

    public string? NumeroExpedienteAnses { get; set; }

    public string? NumeroBeneficio { get; set; }

    public long? TipoExpedienteAdministrativoId { get; set; }

    public string? TipoExpedienteAdministrativoNombre { get; set; }

    // false: administrativo de otro tipo que aparece por sus envíos históricos.
    public bool EsSentenciaJudicial { get; set; }

    public bool Activo { get; set; }

    // Clientes del administrativo, principal primero. Nunca null.
    public IReadOnlyCollection<ClienteExpedienteCobroResponse> Clientes { get; set; } =
        Array.Empty<ClienteExpedienteCobroResponse>();

    public long? ClientePrincipalId { get; set; }

    // Judiciales vinculados al administrativo, más los que tengan envíos suyos aunque ya no
    // estén vinculados. Vacío si el administrativo no tiene judiciales.
    public IReadOnlyCollection<JudicialCobroResponse> Judiciales { get; set; } =
        Array.Empty<JudicialCobroResponse>();

    // El vencimiento más próximo (o el más vencido) entre los envíos vigentes con seguimiento abierto.
    public DateOnly? ProximoVencimiento { get; set; }

    public bool TieneVencidos { get; set; }

    public int CantidadEnviosVigentes { get; set; }
}

public sealed class JudicialCobroResponse
{
    public long ExpedienteId { get; set; }

    public Domain.Enums.TipoExpediente TipoExpediente { get; set; }

    public string? NumeroExpediente { get; set; }

    public string Caratula { get; set; } = string.Empty;

    public long? JuzgadoId { get; set; }

    public string? JuzgadoNombre { get; set; }

    public string? EstadoLegal { get; set; }

    public bool Activo { get; set; }

    // false: el judicial ya no está vinculado al administrativo, pero tiene envíos suyos.
    public bool Vinculado { get; set; }

    // Los demás administrativos que comparten el judicial. Sus envíos no se muestran acá.
    public IReadOnlyCollection<CasoRelacionadoCobroResponse> OtrosCasos { get; set; } =
        Array.Empty<CasoRelacionadoCobroResponse>();

    // Envíos de este administrativo en el judicial, del más reciente al más antiguo.
    // Sin incluirHistoricos, solo los vigentes.
    public IReadOnlyCollection<EnvioCobroResponse> Envios { get; set; } =
        Array.Empty<EnvioCobroResponse>();
}

public sealed class CasoRelacionadoCobroResponse
{
    public long CasoId { get; set; }

    public string Titulo { get; set; } = string.Empty;

    public string? TipoExpedienteAdministrativoNombre { get; set; }

    public bool EsSentenciaJudicial { get; set; }

    public bool Activo { get; set; }
}
