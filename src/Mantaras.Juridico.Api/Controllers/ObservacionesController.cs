using Mantaras.Juridico.Api.Contracts;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Observaciones.Requests;
using Mantaras.Juridico.Application.Features.Observaciones.Responses;
using Mantaras.Juridico.Application.Features.Observaciones.Services;
using Microsoft.AspNetCore.Mvc;

namespace Mantaras.Juridico.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ObservacionesController : ControllerBase
{
    private readonly IObservacionesService _observacionesService;

    public ObservacionesController(
        IObservacionesService observacionesService
    )
    {
        _observacionesService = observacionesService;
    }

    [HttpGet("clientes/{clienteId:long}/observaciones")]
    [ProducesResponseType(
        typeof(IReadOnlyCollection<ObservacionResponse>),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<
        ActionResult<IReadOnlyCollection<ObservacionResponse>>
    > ObtenerPorCliente(
        long clienteId,
        CancellationToken cancellationToken
    )
    {
        var result =
            await _observacionesService.ObtenerPorClienteAsync(
                clienteId,
                cancellationToken
            );

        return result.IsFailure
            ? NotFound(CrearErrorResponse(result.Errors))
            : Ok(result.Value);
    }

    [HttpPost("clientes/{clienteId:long}/observaciones")]
    [ProducesResponseType(
        typeof(ObservacionResponse),
        StatusCodes.Status201Created
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<ActionResult<ObservacionResponse>>
        CrearParaCliente(
            long clienteId,
            [FromBody] CrearObservacionRequest request,
            CancellationToken cancellationToken
        )
    {
        var result =
            await _observacionesService.CrearParaClienteAsync(
                clienteId,
                request,
                cancellationToken
            );

        if (result.IsFailure)
        {
            return ErrorAlta(result.Errors);
        }

        return StatusCode(
            StatusCodes.Status201Created,
            result.Value
        );
    }

    [HttpGet("casos/{casoId:long}/observaciones")]
    [ProducesResponseType(
        typeof(IReadOnlyCollection<ObservacionResponse>),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<
        ActionResult<IReadOnlyCollection<ObservacionResponse>>
    > ObtenerPorCaso(
        long casoId,
        CancellationToken cancellationToken
    )
    {
        var result = await _observacionesService.ObtenerPorCasoAsync(
            casoId,
            cancellationToken
        );

        return result.IsFailure
            ? NotFound(CrearErrorResponse(result.Errors))
            : Ok(result.Value);
    }

    [HttpPost("casos/{casoId:long}/observaciones")]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(
        typeof(ObservacionResponse),
        StatusCodes.Status201Created
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<ActionResult<ObservacionResponse>>
        CrearParaCaso(
            long casoId,
            [FromBody] CrearObservacionRequest request,
            CancellationToken cancellationToken
        )
    {
        var result = await _observacionesService.CrearParaCasoAsync(
            casoId,
            request,
            cancellationToken
        );

        if (result.IsFailure)
        {
            return ErrorAlta(result.Errors);
        }

        return StatusCode(
            StatusCodes.Status201Created,
            result.Value
        );
    }

    [HttpGet("expedientes/{expedienteId:long}/observaciones")]
    [ProducesResponseType(
        typeof(IReadOnlyCollection<ObservacionResponse>),
        StatusCodes.Status200OK
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<
        ActionResult<IReadOnlyCollection<ObservacionResponse>>
    > ObtenerPorExpediente(
        long expedienteId,
        CancellationToken cancellationToken
    )
    {
        var result =
            await _observacionesService.ObtenerPorExpedienteAsync(
                expedienteId,
                cancellationToken
            );

        return result.IsFailure
            ? NotFound(CrearErrorResponse(result.Errors))
            : Ok(result.Value);
    }

    [HttpPost("expedientes/{expedienteId:long}/observaciones")]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(
        typeof(ObservacionResponse),
        StatusCodes.Status201Created
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status400BadRequest
    )]
    [ProducesResponseType(
        typeof(ApiErrorResponse),
        StatusCodes.Status404NotFound
    )]
    public async Task<ActionResult<ObservacionResponse>>
        CrearParaExpediente(
            long expedienteId,
            [FromBody] CrearObservacionRequest request,
            CancellationToken cancellationToken
        )
    {
        var result =
            await _observacionesService.CrearParaExpedienteAsync(
                expedienteId,
                request,
                cancellationToken
            );

        if (result.IsFailure)
        {
            return ErrorAlta(result.Errors);
        }

        return StatusCode(
            StatusCodes.Status201Created,
            result.Value
        );
    }

    [HttpPost("casos/{casoId:long}/observaciones/seguimiento/vista-previa")]
    public Task<ActionResult<SeguimientoResponse>> VistaPreviaCaso(
        long casoId, [FromBody] VistaPreviaMovimientoRequest request, CancellationToken ct) =>
        VistaPrevia(casoId, null, request, ct);

    [HttpPost("expedientes/{expedienteId:long}/observaciones/seguimiento/vista-previa")]
    public Task<ActionResult<SeguimientoResponse>> VistaPreviaExpediente(
        long expedienteId, [FromBody] VistaPreviaMovimientoRequest request, CancellationToken ct) =>
        VistaPrevia(null, expedienteId, request, ct);

    private async Task<ActionResult<SeguimientoResponse>> VistaPrevia(
        long? casoId, long? expedienteId, VistaPreviaMovimientoRequest request, CancellationToken ct)
    {
        var result = await _observacionesService.PrevisualizarAsync(casoId, expedienteId,
            new CrearObservacionRequest { FechaMovimiento = request.FechaMovimiento, Seguimiento = request.Seguimiento }, ct);
        return result.IsFailure ? BadRequest(CrearErrorResponse(result.Errors)) : Ok(result.Value);
    }

    private ActionResult ErrorAlta(IReadOnlyCollection<Error> errors)
    {
        var respuesta = CrearErrorResponse(errors);
        var error = errors.First();
        if (error is FechaSeguimientoCambiada cambio)
            return Conflict(new { respuesta.Errors, cambio.VistaPrevia });
        if (error.Code == "Seguimiento.ClaveReutilizada") return Conflict(respuesta);
        if (error.Code.StartsWith("Seguimiento.") || error.Code == "Observacion.SeguimientoNoCorresponde")
            return BadRequest(respuesta);
        return NotFound(respuesta);
    }

    private static ApiErrorResponse CrearErrorResponse(
        IEnumerable<Error> errors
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
}
