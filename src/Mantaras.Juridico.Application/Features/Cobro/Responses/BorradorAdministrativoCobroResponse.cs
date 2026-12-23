using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Cobro.Responses;

// Datos sugeridos para crear el administrativo de cobro de un judicial. Todos se pueden editar:
// el alta (POST .../administrativo-cobro) recibe un CrearCasoRequest.
public sealed class BorradorAdministrativoCobroResponse
{
    public long ExpedienteId { get; set; }

    // Si el judicial ya tiene un administrativo SENTENCIA JUDICIAL activo: su id (el alta daría 409).
    public long? AdministrativoCobroExistenteId { get; set; }

    public long TipoExpedienteAdministrativoId { get; set; }

    public string TipoExpedienteAdministrativoNombre { get; set; } = string.Empty;

    // La carátula del judicial (recortada a 300 caracteres).
    public string Titulo { get; set; } = string.Empty;

    // Vacía: la elige el usuario (es obligatoria en el alta).
    public string FaseInterna { get; set; } = string.Empty;

    // Se copian de los demás administrativos del judicial solo si todos coinciden; si no, null.
    public string? NumeroExpedienteAnses { get; set; }

    public string? NumeroBeneficio { get; set; }

    public long? TipoBeneficioId { get; set; }

    // Clientes activos de los administrativos del judicial. Si no hay un principal inequívoco,
    // ninguno viene con esPrincipal y el usuario lo tiene que elegir. Vacío si no hay clientes.
    public IReadOnlyCollection<BorradorClienteCobroResponse> Clientes { get; set; } =
        Array.Empty<BorradorClienteCobroResponse>();
}

public sealed class BorradorClienteCobroResponse
{
    public long ClienteId { get; set; }

    public string NombreCompleto { get; set; } = string.Empty;

    public string? Dni { get; set; }

    public string? Cuil { get; set; }

    public TipoParticipacionCliente TipoParticipacion { get; set; }

    public bool EsPrincipal { get; set; }
}
