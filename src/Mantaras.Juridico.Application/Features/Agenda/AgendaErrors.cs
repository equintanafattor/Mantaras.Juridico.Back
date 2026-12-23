using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda;

public static class AgendaErrors
{
    public static readonly Error NoEncontrada = new(
        "Agenda.NoEncontrada",
        "La entrada de agenda solicitada no existe."
    );

    public static readonly Error TipoNoEncontradoOInactivo = new(
        "Agenda.TipoNoEncontradoOInactivo",
        "El tipo de entrada informado no existe o se encuentra inactivo."
    );

    public static readonly Error ClienteNoEncontradoOInactivo = new(
        "Agenda.ClienteNoEncontradoOInactivo",
        "Uno o más clientes informados no existen o se encuentran inactivos."
    );

    public static readonly Error CasoNoEncontradoOInactivo = new(
        "Agenda.CasoNoEncontradoOInactivo",
        "Uno o más expedientes administrativos informados no existen o se encuentran inactivos."
    );

    public static readonly Error ExpedienteNoEncontradoOInactivo = new(
        "Agenda.ExpedienteNoEncontradoOInactivo",
        "Uno o más expedientes judiciales informados no existen o se encuentran inactivos."
    );

    public static readonly Error ResponsableNoEncontradoOInactivo = new(
        "Agenda.ResponsableNoEncontradoOInactivo",
        "Uno o más responsables informados no existen o se encuentran inactivos."
    );

    public static readonly Error FechaVencimientoObligatoria = new(
        "Agenda.FechaVencimientoObligatoria",
        "La fecha de vencimiento es obligatoria para registrar un vencimiento manual."
    );

    // Mismo código que el anterior: el front ya lo muestra en la fecha de vencimiento.
    public static readonly Error VencimientoDeReglaObligatorio = new(
        "Agenda.FechaVencimientoObligatoria",
        "No se puede quitar la fecha de vencimiento de una entrada generada por una regla."
    );

    public static readonly Error ClaveIdempotenciaConOtrosDatos = new(
        "Agenda.ClaveIdempotenciaConOtrosDatos",
        "La clave de idempotencia ya se usó para crear una entrada con otros datos."
    );

    public static readonly Error SinFechaNoPermitida = new(
        "Agenda.SinFechaNoPermitida",
        "Las entradas de una serie o generadas por una regla no pueden quedar sin fecha."
    );

    public static readonly Error ReglaNoEncontrada = new(
        "Agenda.ReglaNoEncontrada",
        "La regla de vencimiento solicitada no existe."
    );

    public static readonly Error NombreReglaDuplicado = new(
        "Agenda.NombreReglaDuplicado",
        "Ya existe una regla de vencimiento con ese nombre."
    );

    public static readonly Error ReglaInactiva = new(
        "Agenda.ReglaInactiva",
        "La regla de vencimiento seleccionada se encuentra inactiva."
    );

    public static readonly Error ReglaDeSistema = new(
        "Agenda.ReglaDeSistema",
        "Esta regla la aplica el sistema desde su propio registro y no se puede aplicar manualmente."
    );

    public static readonly Error OrigenFechaBaseNoEncontrado = new(
        "Agenda.OrigenFechaBaseNoEncontrado",
        "El origen seleccionado para la fecha base no existe o se encuentra inactivo."
    );

    public static readonly Error RecordatorioNoEncontrado = new(
        "Agenda.RecordatorioNoEncontrado",
        "El recordatorio solicitado no existe."
    );

    public static readonly Error RecordatorioAtendido = new(
        "Agenda.RecordatorioAtendido",
        "Los recordatorios atendidos se conservan como historial y no se pueden quitar ni reprogramar."
    );
    public static readonly Error RecordatorioDatosInvalidos = new(
        "Agenda.RecordatorioDatosInvalidos",
        "La base debe ser Inicio o Vencimiento y la anticipación debe estar entre 0 y 525600 minutos."
    );
    public static readonly Error RecordatorioFechaFueraDeRango = new(
        "Agenda.RecordatorioFechaFueraDeRango",
        "La fecha programada del recordatorio queda fuera del rango permitido."
    );

    public static readonly Error RecordatorioDuplicado = new(
        "Agenda.RecordatorioDuplicado",
        "Ya existe un recordatorio activo para esa entrada y fecha."
    );

    public static readonly Error FechaBaseRecordatorioNoDisponible = new(
        "Agenda.FechaBaseRecordatorioNoDisponible",
        "La entrada no posee la fecha requerida para calcular el recordatorio."
    );

    public static readonly Error SeguimientoRetiradoDeCobro = new(
        "Agenda.SeguimientoRetiradoDeCobro",
        "No se puede reabrir este seguimiento porque su envío de cobro fue retirado o anulado. Para seguir, registrá un envío nuevo."
    );

    public static readonly Error PosponerSeguimientoCobro = new(
        "Agenda.PosponerSeguimientoCobro",
        "Los seguimientos de cobro no se pueden posponer. Para cambiar su fecha, edite la entrada."
    );

    public static readonly Error PosponerGeneradaPorRegla = new(
        "Agenda.PosponerGeneradaPorRegla",
        "Las entradas generadas por una regla no se pueden posponer. Para cambiar su fecha, edite la entrada."
    );

    public static readonly Error PosponerFechaPasada = new(
        "Agenda.PosponerFechaPasada",
        "La nueva fecha no puede ser anterior a hoy."
    );

    public static readonly Error PosponerFechaNoPosterior = new(
        "Agenda.PosponerFechaNoPosterior",
        "La nueva fecha tiene que ser posterior a la fecha actual de la entrada."
    );

    public static readonly Error PosponerEntradaCerrada = new(
        "Agenda.PosponerEntradaCerrada",
        "Solo se pueden posponer entradas pendientes, en curso o pospuestas."
    );

    public static readonly Error PosponerPosteriorAlVencimiento = new(
        "Agenda.PosponerPosteriorAlVencimiento",
        "La nueva fecha queda después del vencimiento de la entrada. Para cambiar el vencimiento, edite la entrada."
    );

    public static readonly Error PosponerFechaFueraDeRango = new(
        "Agenda.PosponerFechaFueraDeRango",
        "La nueva fecha deja otras fechas de la entrada fuera del rango permitido."
    );

    public static Error TransicionEstadoInvalida(
        EstadoEntradaAgenda estadoActual,
        EstadoEntradaAgenda estadoSolicitado
    ) => new(
        "Agenda.TransicionEstadoInvalida",
        $"No se puede cambiar una entrada de {estadoActual} a {estadoSolicitado}."
    );
}
