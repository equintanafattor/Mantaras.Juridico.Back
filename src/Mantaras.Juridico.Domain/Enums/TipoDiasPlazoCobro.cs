namespace Mantaras.Juridico.Domain.Enums;

public enum TipoDiasPlazoCobro
{
    // Todos los días.
    Corridos = 1,

    // Hábiles judiciales: excluye sábados, domingos y los días inhábiles activos del calendario.
    Judiciales = 2,
}
