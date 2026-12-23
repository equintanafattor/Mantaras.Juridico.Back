using Mantaras.Juridico.Api.Contracts;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Casos.Requests;
using Mantaras.Juridico.Application.Features.Cobro;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Responses;
using Mantaras.Juridico.Application.Features.Cobro.Services;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Microsoft.AspNetCore.Mvc;

namespace Mantaras.Juridico.Api.Controllers;

// Cobro por administrativo. Requiere sesión (política por defecto), con los mismos permisos
// que editar administrativos y judiciales.
[ApiController]
[Route("api")]
public sealed class CobroController(ICobroService cobro) : ControllerBase
{
    [HttpGet("cobro")]
    [ProducesResponseType(typeof(PagedResponse<AdministrativoCobroResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<AdministrativoCobroResponse>>> Buscar(
        [FromQuery] BuscarCobroRequest request,
        CancellationToken cancellationToken
    ) => Ok(await cobro.BuscarAsync(request, cancellationToken));

    [HttpGet("expedientes/{expedienteId:long}/administrativo-cobro/borrador")]
    [ProducesResponseType(typeof(BorradorAdministrativoCobroResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ObtenerBorrador(long expedienteId, CancellationToken cancellationToken)
    {
        var result = await cobro.ObtenerBorradorAsync(expedienteId, cancellationToken);
        return result.IsFailure ? Fallo(result.Errors) : Ok(result.Value);
    }

    [HttpPost("expedientes/{expedienteId:long}/administrativo-cobro")]
    [ProducesResponseType(typeof(AdministrativoCobroCreadoResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(AdministrativoCobroExistenteResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CrearAdministrativo(
        long expedienteId,
        [FromBody] CrearCasoRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await cobro.CrearAdministrativoAsync(expedienteId, request, cancellationToken);

        if (result.IsFailure)
        {
            return Fallo(result.Errors);
        }

        var creado = result.Value!;
        return Created($"/api/casos/{creado.CasoId}", creado);
    }

    [HttpGet("casos/{casoId:long}/envios-cobro")]
    [ProducesResponseType(typeof(IReadOnlyCollection<EnvioCobroResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListarEnvios(long casoId, CancellationToken cancellationToken)
    {
        var result = await cobro.ListarEnviosDeAdministrativoAsync(casoId, cancellationToken);
        return result.IsFailure ? Fallo(result.Errors) : Ok(result.Value);
    }

    [HttpPost("casos/{casoId:long}/envios-cobro")]
    [ProducesResponseType(typeof(EnvioCobroResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(EnvioCobroResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegistrarEnvio(
        long casoId,
        [FromBody] RegistrarEnvioCobroAdministrativoRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await cobro.RegistrarEnvioAsync(casoId, request, cancellationToken);

        if (result.IsFailure)
        {
            return Fallo(result.Errors);
        }

        var (envio, creado) = result.Value;
        return creado ? Created($"/api/casos/{casoId}/envios-cobro", envio) : Ok(envio);
    }

    [HttpPost("envios-cobro/{envioCobroExpedienteId:long}/anular")]
    [ProducesResponseType(typeof(EnvioCobroResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AnularEnvio(
        long envioCobroExpedienteId,
        [FromBody] AnularEnvioCobroRequest? request,
        CancellationToken cancellationToken
    )
    {
        var result = await cobro.AnularEnvioAsync(
            envioCobroExpedienteId,
            request ?? new AnularEnvioCobroRequest(),
            cancellationToken
        );
        return result.IsFailure ? Fallo(result.Errors) : Ok(result.Value);
    }

    private static readonly HashSet<string> NoEncontrados =
    [
        CobroErrors.JudicialNoEncontrado.Code,
        CobroErrors.AdministrativoNoEncontrado.Code,
        CobroErrors.EnvioNoEncontrado.Code,
    ];

    private static readonly HashSet<string> Conflictos =
    [
        CobroErrors.AdministrativoCobroExistente.Code,
        CobroErrors.ClaveSolicitudReutilizada.Code,
    ];

    private IActionResult Fallo(IReadOnlyCollection<Error> errores)
    {
        var items = errores.Select(error => new ApiErrorItem { Code = error.Code, Message = error.Message }).ToArray();

        if (errores.OfType<AdministrativoCobroExistenteError>().FirstOrDefault() is { } existente)
        {
            return Conflict(new AdministrativoCobroExistenteResponse { Errors = items, CasoId = existente.CasoId });
        }

        var cuerpo = new ApiErrorResponse { Errors = items };

        if (errores.Any(error => NoEncontrados.Contains(error.Code)))
        {
            return NotFound(cuerpo);
        }

        return errores.Any(error => Conflictos.Contains(error.Code)) ? Conflict(cuerpo) : BadRequest(cuerpo);
    }
}
