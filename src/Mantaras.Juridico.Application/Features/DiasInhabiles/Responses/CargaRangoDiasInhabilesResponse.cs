using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.DiasInhabiles.Responses;

public enum MotivoOmisionDiaInhabil
{
    // Ya hay un día inhábil activo en la fecha: se conserva como está.
    YaExiste = 1,

    // Hay un registro inactivo en la fecha: no se reactiva automáticamente.
    Inactivo = 2,
}

public sealed class CargaRangoDiasInhabilesResponse
{
    public DateOnly FechaDesde { get; set; }

    public DateOnly FechaHasta { get; set; }

    // TotalDias = Agregados + OmitidosActivos + OmitidosInactivos.
    public int TotalDias { get; set; }

    public int Agregados { get; set; }

    public int OmitidosActivos { get; set; }

    public int OmitidosInactivos { get; set; }

    // Todas las fechas omitidas, en orden, con los datos del registro existente.
    public IReadOnlyCollection<DiaInhabilOmitidoResponse> Omitidos { get; set; } =
        Array.Empty<DiaInhabilOmitidoResponse>();
}

public sealed class DiaInhabilOmitidoResponse
{
    public long DiaInhabilId { get; set; }

    public DateOnly Fecha { get; set; }

    public string Descripcion { get; set; } = string.Empty;

    public bool Activo { get; set; }

    public OrigenDiaInhabil Origen { get; set; }

    public MotivoOmisionDiaInhabil Motivo { get; set; }
}
