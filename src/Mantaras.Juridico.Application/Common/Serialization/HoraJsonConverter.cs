using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mantaras.Juridico.Application.Common.Serialization;

// El conversor de TimeOnly de .NET 8 exige segundos: "08:30" daba 400 y solo "08:30:00"
// funcionaba. Este acepta también "HH:mm" (lo que envía un <input type="time"> sin step)
// y responde siempre "HH:mm:ss", como hasta ahora. Aplica a todos los campos de hora.
public sealed class HoraJsonConverter : JsonConverter<TimeOnly>
{
    private static readonly string[] Formatos =
    {
        "HH:mm",
        "H:mm",
        "HH:mm:ss",
        "H:mm:ss",
        "HH:mm:ss.FFFFFFF",
    };

    public override TimeOnly Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (
            reader.TokenType == JsonTokenType.String
            && TimeOnly.TryParseExact(
                reader.GetString(),
                Formatos,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var hora
            )
        )
        {
            return hora;
        }

        throw new JsonException("La hora debe tener el formato HH:mm o HH:mm:ss.");
    }

    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(
            value.ToString(
                value.Ticks % TimeSpan.TicksPerSecond == 0 ? "HH:mm:ss" : "HH:mm:ss.FFFFFFF",
                CultureInfo.InvariantCulture
            )
        );
}
