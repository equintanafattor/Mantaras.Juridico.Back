using System.Security.Cryptography;
using System.Text.Json;
using Mantaras.Juridico.Application.Common.Exceptions;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Agenda.Validators;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Responses;
using Mantaras.Juridico.Application.Features.Observaciones.Requests;
using Mantaras.Juridico.Application.Features.Observaciones.Responses;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Observaciones.Services;

public sealed record FechaSeguimientoCambiada(SeguimientoResponse VistaPrevia)
    : Error("Seguimiento.FechaCambiada", "Cambió la fecha calculada. Confirmá la nueva fecha.");

public sealed partial class ObservacionesService
{
    public async Task<Result<SeguimientoResponse>> PrevisualizarAsync(
        long? casoId, long? expedienteId, CrearObservacionRequest request, CancellationToken ct)
    {
        if (request.FechaMovimiento == DateOnly.MinValue)
            return Result<SeguimientoResponse>.Failure(new Error("Seguimiento.Invalido", "Fecha de movimiento inválida."));
        var movimiento = CrearObservacion(request);
        movimiento.CasoId = casoId;
        movimiento.ExpedienteId = expedienteId;
        movimiento.FechaMovimiento = request.FechaMovimiento ?? ObtenerHoyArgentina();
        return await PrepararAsync(movimiento, request.Seguimiento, ct);
    }

    private async Task<Result<SeguimientoResponse>> PrepararAsync(
        Observacion movimiento, SeguimientoRequest? datos, CancellationToken ct)
    {
        static Result<SeguimientoResponse> Invalido(string mensaje) =>
            Result<SeguimientoResponse>.Failure(new Error("Seguimiento.Invalido", mensaje));

        if (datos is null || string.IsNullOrWhiteSpace(datos.Titulo) || datos.Titulo.Length > 300)
            return Invalido("Informá un título de hasta 300 caracteres.");

        if (datos.Aviso is { } aviso)
        {
            var validacion = new CrearRecordatorioAgendaRequestValidator().Validate(aviso);
            if (!validacion.IsValid)
                return Invalido(validacion.Errors[0].ErrorMessage);
        }

        if (movimiento.CasoId.HasValue == movimiento.ExpedienteId.HasValue
            || movimiento.CasoId is long caso && !await _agenda.ExistenCasosActivosAsync([caso], ct)
            || movimiento.ExpedienteId is long exp && !await _agenda.ExistenExpedientesActivosAsync([exp], ct))
            return Invalido("El administrativo o judicial no existe o está inactivo.");

        var tipo = await _agenda.ObtenerTipoPorIdAsync(datos.TipoEntradaAgendaId, ct);
        if (tipo is not { Activo: true })
            return Invalido("Elegí una categoría activa de Agenda.");

        DateOnly fecha;
        int[] faltantes = [];
        try
        {
            if (datos.FechaExacta is DateOnly exacta && exacta != default
                && datos.FechaBase is null && datos.DiasHabiles is null)
                fecha = exacta;
            else if (datos.FechaExacta is null && datos.FechaBase is DateOnly inicio && inicio != default
                && datos.DiasHabiles is >= 1 and <= 36500)
            {
                fecha = ComputoAgenda.CalcularFecha(inicio, new ReglaVencimiento
                {
                    TipoComputo = TipoComputoPlazo.DiasHabiles,
                    CantidadDias = datos.DiasHabiles.Value,
                    SentidoCalculo = SentidoCalculoPlazo.Despues
                }, (await _agenda.ObtenerDiasInhabilesActivosAsync(ct)).ToHashSet());
                faltantes = await ComputoAgenda.ObtenerAniosSinCalendarioAsync(_agenda, inicio, fecha, ct);
            }
            else
                return Invalido("Informá una fecha exacta o una fecha base con 1 a 36500 días hábiles.");

            var entrada = new EntradaAgenda
            {
                TipoEntrada = tipo,
                TipoEntradaAgendaId = tipo.TipoEntradaAgendaId,
                Titulo = datos.Titulo.Trim(),
                Clase = ClaseEntradaAgenda.Tarea,
                Estado = EstadoEntradaAgenda.Pendiente,
                FechaInicio = fecha,
                FechaVencimiento = fecha,
                FechaBaseMovimiento = datos.FechaBase,
                DiasHabilesMovimiento = datos.DiasHabiles,
                FechaCreacion = movimiento.FechaCreacion,
                UsuarioCreacion = movimiento.UsuarioCreacion
            };
            if (movimiento.CasoId is long c)
                entrada.Casos.Add(new EntradaAgendaCaso { CasoId = c });
            else
                entrada.Expedientes.Add(new EntradaAgendaExpediente { ExpedienteId = movimiento.ExpedienteId!.Value });

            RecordatoriosAgendaFactory.AgregarPredeterminadosDeTipo(entrada,
                tipo.RecordatoriosPredeterminados, entrada.FechaCreacion, _currentUser.Usuario);
            if (datos.Aviso is not null)
                RecordatoriosAgendaFactory.AgregarManual(entrada, datos.Aviso);
            movimiento.Seguimiento = entrada;
            return Result<SeguimientoResponse>.Success(Resumen(movimiento, fecha, faltantes));
        }
        catch (ArgumentOutOfRangeException)
        {
            return Invalido("La fecha calculada o el aviso excede el rango admitido.");
        }
    }

    private static SeguimientoResponse Resumen(Observacion movimiento, DateOnly fecha, int[] faltantes)
    {
        var entrada = movimiento.Seguimiento!;
        var hoy = ObtenerHoyArgentina();
        List<string> alertas = [];
        if (movimiento.FechaMovimiento < hoy) alertas.Add("MovimientoRetroactivo");
        if (entrada.FechaBaseMovimiento < hoy) alertas.Add("BaseRetroactiva");
        if (fecha < hoy) alertas.Add("SeguimientoVencido");
        return new(entrada.EntradaAgendaId == 0 ? null : entrada.EntradaAgendaId, fecha,
            entrada.Recordatorios.Count(x => x.Origen == OrigenRecordatorioAgenda.Categoria),
            entrada.Recordatorios.Any(x => x.Origen == OrigenRecordatorioAgenda.Manual),
            AdvertenciaCalendarioResponse.DesdeAnios(faltantes), alertas);
    }

    private async Task<Result<ObservacionResponse>> GuardarSeguimientoAsync(
        Observacion movimiento, CrearObservacionRequest request, CancellationToken ct)
    {
        var datos = request.Seguimiento!;
        if (datos.ClaveIdempotencia is not Guid clave || clave == Guid.Empty
            || datos.FechaConfirmada is not DateOnly confirmada)
            return Result<ObservacionResponse>.Failure(new Error("Seguimiento.ConfirmacionRequerida",
                "Informá clave de idempotencia y fecha confirmada."));

        var huella = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            movimiento.CasoId, movimiento.ExpedienteId, _currentUser.UsuarioId, request
        })));

        Result<ObservacionResponse> Reintento(Observacion guardado)
        {
            if (guardado.HuellaSeguimiento != huella)
                return Result<ObservacionResponse>.Failure(new Error("Seguimiento.ClaveReutilizada",
                    "La clave ya fue usada con otros datos."));
            var respuesta = MapearResponse(guardado);
            respuesta.Seguimiento = JsonSerializer.Deserialize<SeguimientoResponse>(guardado.ResumenSeguimiento!)!
                with { EntradaAgendaId = guardado.Seguimiento!.EntradaAgendaId };
            return Result<ObservacionResponse>.Success(respuesta);
        }

        var previo = await _observacionRepository.BuscarSeguimientoAsync(clave, ct);
        if (previo is not null) return Reintento(previo);

        var resultado = await PrepararAsync(movimiento, datos, ct);
        if (resultado.IsFailure) return Result<ObservacionResponse>.Failure(resultado.Errors);
        if (resultado.Value!.FechaCalculada != confirmada)
            return Result<ObservacionResponse>.Failure(new FechaSeguimientoCambiada(resultado.Value));

        movimiento.ClaveSeguimiento = clave;
        movimiento.HuellaSeguimiento = huella;
        // Conservar avisos y advertencias del alta aunque luego cambien el calendario o la tarea.
        movimiento.ResumenSeguimiento = JsonSerializer.Serialize(resultado.Value);
        // EF inserta el grafo completo en la transacción de un único SaveChanges.
        await _observacionRepository.AgregarAsync(movimiento, ct);
        try
        {
            await _agenda.GuardarCambiosAsync(ct);
        }
        catch (RegistroConcurrenteException)
        {
            _agenda.DescartarCambios();
            var ganador = await _observacionRepository.BuscarSeguimientoAsync(clave, ct);
            if (ganador is null) throw;
            return Reintento(ganador);
        }

        var respuesta = MapearResponse(movimiento);
        respuesta.Seguimiento = resultado.Value with { EntradaAgendaId = movimiento.Seguimiento!.EntradaAgendaId };
        return Result<ObservacionResponse>.Success(respuesta);
    }
}
