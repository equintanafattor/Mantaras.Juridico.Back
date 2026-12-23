using Mantaras.Juridico.Api.Contracts;
using Mantaras.Juridico.Api.Middleware;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Expedientes;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Microsoft.AspNetCore.Mvc;

namespace Mantaras.Juridico.Api.Controllers;

[ApiController]
[Route("api/expedientes")]
public sealed class ExpedientesController : ControllerBase
{
    private readonly IExpedientesService _expedientesService;

    public ExpedientesController(
        IExpedientesService expedientesService
    )
    {
        _expedientesService = expedientesService;
    }

    [HttpPost]
    [ProducesResponseType(
        typeof(ExpedienteResponse),
        StatusCodes.Status201Created
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    public async Task<ActionResult<ExpedienteResponse>> Crear(
        [FromBody] CrearExpedienteRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _expedientesService.CrearAsync(
            request,
            cancellationToken
        );

        if (result.IsFailure)
        {
            return BadRequest(CrearErrorResponse(result.Errors));
        }

        var expediente = result.Value!;

        return CreatedAtAction(
            nameof(ObtenerPorId),
            new { expedienteId = expediente.ExpedienteId },
            expediente
        );
    }

    [HttpGet("{expedienteId:long}")]
    [ProducesResponseType(
        typeof(ExpedienteDetalleResponse),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<ActionResult<ExpedienteDetalleResponse>> ObtenerPorId(
        long expedienteId,
        CancellationToken cancellationToken
    )
    {
        var result = await _expedientesService.ObtenerPorIdAsync(
            expedienteId,
            cancellationToken
        );

        if (result.IsFailure)
        {
            return NotFound(CrearErrorResponse(result.Errors));
        }

        return Ok(result.Value);
    }

    [HttpGet]
    [ProducesResponseType(
        typeof(PagedResponse<ExpedienteListadoResponse>),
        StatusCodes.Status200OK
    )]
    public async Task<ActionResult<PagedResponse<ExpedienteListadoResponse>>> Buscar(
        [FromQuery] BuscarExpedientesRequest request,
        CancellationToken cancellationToken
    )
    {
        var response = await _expedientesService.BuscarAsync(
            request,
            cancellationToken
        );

        return Ok(response);
    }

    // Contrato anterior (una fila por judicial). Reemplazo: GET /api/cobro.
    [HttpGet("cobro")]
    [RutaAnteriorCobro]
    [ProducesResponseType(
        typeof(PagedResponse<ExpedienteCobroResponse>),
        StatusCodes.Status200OK
    )]
    public async Task<ActionResult<PagedResponse<ExpedienteCobroResponse>>> BuscarCobro(
        [FromQuery] BuscarExpedientesCobroRequest request,
        CancellationToken cancellationToken
    )
    {
        var response = await _expedientesService.BuscarCobroAsync(
            request,
            cancellationToken
        );

        return Ok(response);
    }

    // Con envioCobro es el contrato anterior de cobro. Reemplazo: POST /api/casos/{casoId}/envios-cobro.
    [HttpPut("{expedienteId:long}")]
    [RutaAnteriorCobro(SoloConArgumento = "request")]
    [ProducesResponseType(
        typeof(ExpedienteResponse),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<ActionResult<ExpedienteResponse>> Actualizar(
        long expedienteId,
        [FromBody] ActualizarExpedienteRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _expedientesService.ActualizarAsync(
            expedienteId,
            request,
            cancellationToken
        );

        if (result.IsFailure)
        {
            var errorResponse = CrearErrorResponse(result.Errors);

            if (ContieneError(
                result.Errors,
                ExpedienteErrors.NoEncontrado
            ))
            {
                return NotFound(errorResponse);
            }

            return BadRequest(errorResponse);
        }

        return Ok(result.Value);
    }

    // Agrega un judicial existente a un administrativo sin reemplazar sus otros vínculos.
    // 201 si se creó el vínculo; 200 si ya existía (no se duplica ni se modifica nada).
    [HttpPost("~/api/casos/{casoId:long}/expedientes/{expedienteId:long}")]
    [ProducesResponseType(
        typeof(VinculoCasoExpedienteResponse),
        StatusCodes.Status201Created
    )]
    [ProducesResponseType(
        typeof(VinculoCasoExpedienteResponse),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<ActionResult<VinculoCasoExpedienteResponse>> VincularCaso(
        long casoId,
        long expedienteId,
        CancellationToken cancellationToken
    )
    {
        var result = await _expedientesService.VincularCasoAsync(
            casoId,
            expedienteId,
            cancellationToken
        );

        if (result.IsFailure)
        {
            var errorResponse = CrearErrorResponse(result.Errors);

            if (ContieneError(
                result.Errors,
                ExpedienteErrors.NoEncontrado
            ))
            {
                return NotFound(errorResponse);
            }

            return BadRequest(errorResponse);
        }

        var vinculo = result.Value!;

        return vinculo.Creado
            ? CreatedAtAction(nameof(ObtenerPorId), new { expedienteId }, vinculo)
            : Ok(vinculo);
    }

    // Contrato anterior. Reemplazo: POST /api/envios-cobro/{id}/anular.
    [HttpPatch("{expedienteId:long}/quitar-de-cobro")]
    [RutaAnteriorCobro]
    [ProducesResponseType(
        typeof(EnvioCobroResponse),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<ActionResult<EnvioCobroResponse>> QuitarDeCobro(
        long expedienteId,
        CancellationToken cancellationToken
    )
    {
        var result = await _expedientesService.QuitarDeCobroAsync(
            expedienteId,
            cancellationToken
        );

        if (result.IsFailure)
        {
            var errorResponse = CrearErrorResponse(result.Errors);

            if (ContieneError(
                result.Errors,
                ExpedienteErrors.NoEncontrado
            ))
            {
                return NotFound(errorResponse);
            }

            return BadRequest(errorResponse);
        }

        return Ok(result.Value);
    }

    [HttpDelete("{expedienteId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    public async Task<IActionResult> DarDeBaja(
        long expedienteId,
        CancellationToken cancellationToken
    )
    {
        var result = await _expedientesService.DarDeBajaAsync(
            expedienteId,
            cancellationToken
        );

        if (result.IsFailure)
        {
            var errorResponse = CrearErrorResponse(result.Errors);

            if (ContieneError(
                result.Errors,
                ExpedienteErrors.NoEncontrado
            ))
            {
                return NotFound(errorResponse);
            }

            return BadRequest(errorResponse);
        }

        return NoContent();
    }

    [HttpPatch("{expedienteId:long}/restaurar")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<IActionResult> Restaurar(
        long expedienteId,
        CancellationToken cancellationToken
    )
    {
        var result = await _expedientesService.RestaurarAsync(
            expedienteId,
            cancellationToken
        );

        if (result.IsFailure)
        {
            var errorResponse = CrearErrorResponse(result.Errors);

            if (ContieneError(
                result.Errors,
                ExpedienteErrors.NoEncontrado
            ))
            {
                return NotFound(errorResponse);
            }

            return BadRequest(errorResponse);
        }

        return NoContent();
    }

    private static ApiErrorResponse CrearErrorResponse(
        IReadOnlyCollection<Error> errors
    )
    {
        return new ApiErrorResponse
        {
            Errors = errors
                .Select(error => new ApiErrorItem
                {
                    Code = error.Code,
                    Message = error.Message,
                })
                .ToArray(),
        };
    }

    private static bool ContieneError(
        IReadOnlyCollection<Error> errors,
        Error expectedError
    )
    {
        return errors.Any(
            error => error.Code == expectedError.Code
        );
    }
}