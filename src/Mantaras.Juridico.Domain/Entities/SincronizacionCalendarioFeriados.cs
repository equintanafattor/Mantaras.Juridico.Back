namespace Mantaras.Juridico.Domain.Entities;

// Una fila por confirmación aplicada. CalendarioFeriadosImportado guarda solo la última:
// este historial conserva la procedencia de las anteriores (por ejemplo, al cambiar de proveedor).
public sealed class SincronizacionCalendarioFeriados
{
    public long SincronizacionCalendarioFeriadosId { get; set; }

    public int Anio { get; set; }

    public string Fuente { get; set; } = string.Empty;

    public string UrlFuente { get; set; } = string.Empty;

    // null si la fuente no informa fecha de publicación (ArgentinaDatos no la informa).
    public DateTime? FechaPublicacionFuente { get; set; }

    public DateTime FechaSincronizacion { get; set; }

    public string? UsuarioSincronizacion { get; set; }

    public string ClaveConfirmacion { get; set; } = string.Empty;

    public int Creados { get; set; }

    public int Actualizados { get; set; }

    public int Existentes { get; set; }

    public int Conflictos { get; set; }

    public int RevisionIncluidos { get; set; }

    public CalendarioFeriadosImportado Calendario { get; set; } = null!;
}
