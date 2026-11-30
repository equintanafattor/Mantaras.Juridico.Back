using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mantaras.Juridico.Application.Features.Agenda.Requests;

namespace Mantaras.Juridico.Application.Features.Agenda.Services;

// Resume los datos de un alta para saber si un reintento pide lo mismo.
// Normaliza igual que el alta (textos sin espacios sobrantes, ids sin importar el orden).
internal static class HuellaAltaAgenda
{
    // Los null se omiten: sumar un campo opcional no cambia las huellas ya guardadas.
    private static readonly JsonSerializerOptions Opciones = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Calcular(GuardarEntradaAgendaRequest request)
    {
        var datos = new
        {
            request.TipoEntradaAgendaId,
            Titulo = request.Titulo.Trim(),
            Descripcion = string.IsNullOrWhiteSpace(request.Descripcion)
                ? null
                : request.Descripcion.Trim(),
            request.Prioridad,
            request.Clase,
            request.FechaInicio,
            request.HoraInicio,
            request.FechaFin,
            request.HoraFin,
            request.FechaVencimiento,
            request.HoraVencimiento,
            ClienteIds = request.ClienteIds.Order(),
            CasoIds = request.CasoIds.Order(),
            ExpedienteIds = request.ExpedienteIds.Order(),
            ResponsableIds = request.ResponsableIds.Order(),
            Recurrencia = request.Recurrencia is { } r
                ? new { r.Frecuencia, r.Intervalo, r.CantidadOcurrencias }
                : null,
        };

        return Convert.ToHexString(
            SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(datos, Opciones))
        );
    }
}
