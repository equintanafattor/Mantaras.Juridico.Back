using Mantaras.Juridico.Application.Common.Results;

namespace Mantaras.Juridico.Application.Features.Cobro;

public static class CobroErrors
{
    public static readonly Error JudicialNoEncontrado = new(
        "Cobro.JudicialNoEncontrado",
        "El expediente judicial no existe."
    );

    public static readonly Error JudicialInactivo = new(
        "Cobro.JudicialInactivo",
        "El expediente judicial está dado de baja."
    );

    public static readonly Error TipoSentenciaNoDisponible = new(
        "Cobro.TipoSentenciaNoDisponible",
        "El tipo de expediente administrativo SENTENCIA JUDICIAL no existe o está inactivo. Revisalo en el catálogo de tipos."
    );

    public static readonly Error TipoAdministrativoNoPermitido = new(
        "Cobro.TipoAdministrativoNoPermitido",
        "El administrativo de cobro siempre es de tipo SENTENCIA JUDICIAL. No informes otro tipo."
    );

    // 409: el judicial ya tiene un administrativo de cobro activo (la respuesta trae su casoId).
    public static readonly Error AdministrativoCobroExistente = new(
        "Cobro.AdministrativoCobroExistente",
        "El expediente judicial ya tiene un administrativo SENTENCIA JUDICIAL activo."
    );

    public static readonly Error AdministrativoNoEncontrado = new(
        "Cobro.AdministrativoNoEncontrado",
        "El expediente administrativo no existe."
    );

    public static readonly Error AdministrativoInactivo = new(
        "Cobro.AdministrativoInactivo",
        "El expediente administrativo está dado de baja."
    );

    public static readonly Error AdministrativoNoEsDeCobro = new(
        "Cobro.AdministrativoNoEsDeCobro",
        "Los envíos de cobro se registran en un administrativo de tipo SENTENCIA JUDICIAL."
    );

    public static readonly Error JudicialNoVinculado = new(
        "Cobro.JudicialNoVinculado",
        "El expediente judicial no está vinculado a este administrativo."
    );

    // 409: misma claveSolicitud con otros datos.
    public static readonly Error ClaveSolicitudReutilizada = new(
        "Cobro.ClaveSolicitudReutilizada",
        "La clave de solicitud ya se usó para registrar otro envío con datos distintos. Generá una clave nueva."
    );

    public static readonly Error EnvioNoEncontrado = new(
        "Cobro.EnvioNoEncontrado",
        "El envío de cobro no existe."
    );

    public static readonly Error EnvioRetirado = new(
        "Cobro.EnvioRetirado",
        "El envío fue retirado de cobro y se conserva solo como historial: no se puede anular."
    );
}
