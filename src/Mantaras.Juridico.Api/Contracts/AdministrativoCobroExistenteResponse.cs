namespace Mantaras.Juridico.Api.Contracts;

// 409 Cobro.AdministrativoCobroExistente: mismo formato de errores, más el administrativo existente.
public sealed class AdministrativoCobroExistenteResponse
{
    public required IReadOnlyCollection<ApiErrorItem> Errors { get; init; }

    public required long CasoId { get; init; }
}
