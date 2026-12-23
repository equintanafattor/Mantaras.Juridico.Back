using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.DiasInhabiles.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Cobro.Services;

// Requiere el envío con AgendaGeneracionRegla.EntradaAgenda cargadas.
public static class EnvioCobroMapper
{
    // Para el contrato anterior (envioCobro del judicial y rutas por judicial), que no conoce la
    // anulación: un envío anulado se informa como retirado, con la fecha y el usuario de la
    // anulación, para que el frontend publicado no ofrezca «Quitar de cobro» ni lo cuente en cobro.
    // estado, anulado y los campos de anulación siguen informando el dato real.
    public static EnvioCobroResponse MapearContratoAnterior(EnvioCobroExpediente envio, DateOnly fechaActual)
    {
        var response = Mapear(envio, fechaActual);

        if (response.Anulado && !response.Retirado)
        {
            response.Retirado = true;
            response.FechaRetiro = response.FechaAnulacion;
            response.UsuarioRetiro = response.UsuarioAnulacion;
        }

        return response;
    }

    public static EnvioCobroResponse Mapear(EnvioCobroExpediente envio, DateOnly fechaActual)
    {
        var generacion = envio.AgendaGeneracionRegla;
        var entrada = generacion.EntradaAgenda;
        var fechaSeguimiento = CriteriosAgenda.FechaDeRegla(entrada);
        var diasParaSeguimiento = fechaSeguimiento.DayNumber - fechaActual.DayNumber;

        return new EnvioCobroResponse
        {
            EnvioCobroExpedienteId = envio.EnvioCobroExpedienteId,
            CasoId = envio.CasoId,
            ExpedienteId = envio.ExpedienteId,
            TipoDocumento = envio.TipoDocumento,
            FechaEnvio = envio.FechaEnvio,
            Plazo = envio is { PlazoCantidad: { } cantidad, PlazoTipoDias: { } tipoDias }
                ? new PlazoCobroResponse
                {
                    Cantidad = cantidad,
                    TipoDias = tipoDias,
                    Descripcion = DescribirPlazo(cantidad, tipoDias),
                }
                : null,
            Estado = envio.Estado,
            AgendaGeneracionReglaId = generacion.AgendaGeneracionReglaId,
            ReglaVencimientoId = generacion.ReglaVencimientoId,
            EntradaAgendaId = generacion.EntradaAgendaId,
            FechaVencimiento = entrada.FechaVencimiento,
            FechaSeguimiento = fechaSeguimiento,
            EstadoSeguimiento = entrada.Estado,
            DiasParaSeguimiento = diasParaSeguimiento,
            SeguimientoVencido = EstaVencido(envio, fechaActual),
            Advertencias = AdvertenciaCalendarioResponse.DesdeAnios(generacion.AniosSinCalendario),
            FechaRegistro = envio.FechaCreacion,
            UsuarioRegistro = envio.UsuarioCreacion,
            Retirado = envio.FechaRetiro.HasValue,
            FechaRetiro = envio.FechaRetiro,
            UsuarioRetiro = envio.UsuarioRetiro,
            Anulado = envio.FechaAnulacion.HasValue,
            FechaAnulacion = envio.FechaAnulacion,
            UsuarioAnulacion = envio.UsuarioAnulacion,
            MotivoAnulacion = envio.MotivoAnulacion,
        };
    }

    // Mismo criterio que Agenda: un seguimiento Completado o Cancelado no está vencido.
    // Un envío anulado o retirado tampoco.
    public static bool EstaVencido(EnvioCobroExpediente envio, DateOnly fechaActual) =>
        TieneSeguimientoAbierto(envio)
        && CriteriosAgenda.FechaDeRegla(envio.AgendaGeneracionRegla.EntradaAgenda) < fechaActual;

    public static bool TieneSeguimientoAbierto(EnvioCobroExpediente envio) =>
        envio.Vigente && CriteriosAgenda.EstaAbierta(envio.AgendaGeneracionRegla.EntradaAgenda.Estado);

    public static string DescribirPlazo(int cantidad, TipoDiasPlazoCobro tipoDias) =>
        (cantidad == 1, tipoDias) switch
        {
            (true, TipoDiasPlazoCobro.Corridos) => "1 día corrido",
            (true, _) => "1 día judicial",
            (false, TipoDiasPlazoCobro.Corridos) => $"{cantidad} días corridos",
            (false, _) => $"{cantidad} días judiciales",
        };

    // Envíos de un judicial o administrativo: el más reciente primero.
    public static IOrderedEnumerable<EnvioCobroExpediente> Ordenar(
        IEnumerable<EnvioCobroExpediente> envios
    ) =>
        envios.OrderByDescending(x => x.FechaEnvio).ThenByDescending(x => x.EnvioCobroExpedienteId);
}
