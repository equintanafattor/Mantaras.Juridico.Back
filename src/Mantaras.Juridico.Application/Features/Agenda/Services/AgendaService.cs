using Mantaras.Juridico.Application.Common.Exceptions;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Agenda.Services;

public sealed class AgendaService : IAgendaService
{
    private readonly IAgendaRepository _agendaRepository;
    private readonly ICurrentUserService _currentUser;
    private readonly AgendaOptions _options;

    public AgendaService(
        IAgendaRepository agendaRepository,
        ICurrentUserService currentUser,
        AgendaOptions options
    )
    {
        _agendaRepository = agendaRepository;
        _currentUser = currentUser;
        _options = options;
    }

    public async Task<OpcionesAgendaResponse> ObtenerOpcionesAsync(CancellationToken cancellationToken = default)
    {
        var opciones = await _agendaRepository.ObtenerOpcionesAsync(cancellationToken);
        opciones.PermiteSinFecha = _options.PermitirSinFecha;
        return opciones;
    }

    public async Task<Result<EntradaAgendaResponse>> CrearAsync(
        GuardarEntradaAgendaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await CrearUnaVezAsync(request, cancellationToken);
        }
        catch (RegistroConcurrenteException) when (request.ClaveIdempotencia is not null)
        {
            // Otra solicitud con la misma clave se guardó primero: se descarta
            // lo pendiente y se reintenta, que compara los datos con los de esa entrada.
            _agendaRepository.DescartarCambios();
            return await CrearUnaVezAsync(request, cancellationToken);
        }
    }

    private async Task<Result<EntradaAgendaResponse>> CrearUnaVezAsync(
        GuardarEntradaAgendaRequest request,
        CancellationToken cancellationToken
    )
    {
        var clave = request.ClaveIdempotencia?.Trim();
        var huella = clave is null ? null : HuellaAltaAgenda.Calcular(request);

        // Antes de validar referencias: el reintento tiene que devolver la entrada
        // aunque, por ejemplo, se haya dado de baja su cliente después del alta.
        if (clave is not null)
        {
            var existente = await _agendaRepository.ObtenerPorClaveIdempotenciaAsync(
                clave,
                cancellationToken
            );

            if (existente is not null)
            {
                return existente.HuellaIdempotencia == huella
                    ? await ResponderAsync(existente.EntradaAgendaId, cancellationToken)
                    : Result<EntradaAgendaResponse>.Failure(
                        AgendaErrors.ClaveIdempotenciaConOtrosDatos
                    );
            }
        }

        var validacion = await ValidarReferenciasAsync(
            request,
            cancellationToken
        );

        if (validacion.IsFailure)
        {
            return Result<EntradaAgendaResponse>.Failure(validacion.Errors);
        }

        var ahora = DateTime.UtcNow;
        var entrada = new EntradaAgenda
        {
            TipoEntradaAgendaId = request.TipoEntradaAgendaId,
            TipoEntrada = validacion.Value!,
            Titulo = request.Titulo.Trim(),
            Descripcion = NormalizarOpcional(request.Descripcion),
            Prioridad = request.Prioridad,
            Clase = request.Clase,
            FechaInicio = request.FechaInicio,
            HoraInicio = request.HoraInicio,
            FechaFin = request.FechaFin,
            HoraFin = request.HoraFin,
            FechaVencimiento = request.FechaVencimiento,
            HoraVencimiento = request.HoraVencimiento,
            ClaveIdempotencia = clave,
            HuellaIdempotencia = huella,
            ZonaHoraria = EntradaAgenda.ZonaHorariaPredeterminada,
            FechaCreacion = ahora,
            UsuarioCreacion = _currentUser.Usuario,
            Activo = true,
        };

        ReemplazarRelaciones(entrada, request);
        RecordatoriosAgendaFactory.AgregarPredeterminadosDeTipo(
            entrada,
            validacion.Value!.RecordatoriosPredeterminados,
            ahora,
            _currentUser.Usuario
        );

        if (request.Recurrencia is { } repeticion)
        {
            // El validador exige la fecha de inicio cuando hay recurrencia.
            var inicio = request.FechaInicio!.Value;
            var fechas = GenerarFechas(inicio, repeticion);
            var serie = new RecurrenciaAgenda
            {
                Frecuencia = repeticion.Frecuencia,
                Intervalo = repeticion.Intervalo,
                FechaInicio = inicio,
                FechaFin = fechas[^1],
                MaximoOcurrencias = fechas.Count,
                OcurrenciasGeneradas = fechas.Count,
                ZonaHoraria = entrada.ZonaHoraria,
                FechaCreacion = ahora,
                UsuarioCreacion = _currentUser.Usuario,
                Activo = true,
            };
            entrada.Recurrencia = serie;
            for (var i = 1; i < fechas.Count; i++)
            {
                var desplazamiento = fechas[i].DayNumber - inicio.DayNumber;
                var ocurrencia = new EntradaAgenda
                {
                    Recurrencia = serie,
                    TipoEntradaAgendaId = entrada.TipoEntradaAgendaId,
                    TipoEntrada = validacion.Value!,
                    Titulo = entrada.Titulo,
                    Descripcion = entrada.Descripcion,
                    Prioridad = entrada.Prioridad,
                    Clase = entrada.Clase,
                    FechaInicio = fechas[i],
                    HoraInicio = entrada.HoraInicio,
                    FechaFin = entrada.FechaFin?.AddDays(desplazamiento),
                    HoraFin = entrada.HoraFin,
                    FechaVencimiento = entrada.FechaVencimiento?.AddDays(desplazamiento),
                    HoraVencimiento = entrada.HoraVencimiento,
                    ZonaHoraria = entrada.ZonaHoraria,
                    FechaCreacion = ahora,
                    UsuarioCreacion = _currentUser.Usuario,
                    Activo = true,
                };
                ReemplazarRelaciones(ocurrencia, request);
                RecordatoriosAgendaFactory.AgregarPredeterminadosDeTipo(
                    ocurrencia, validacion.Value!.RecordatoriosPredeterminados, ahora, _currentUser.Usuario
                );
                await _agendaRepository.AgregarAsync(ocurrencia, cancellationToken);
            }
        }
        await _agendaRepository.AgregarAsync(entrada, cancellationToken);
        await _agendaRepository.GuardarCambiosAsync(cancellationToken);

        return await ResponderAsync(entrada.EntradaAgendaId, cancellationToken);
    }

    public Task<Result<EntradaAgendaResponse>> CrearVencimientoManualAsync(
        GuardarEntradaAgendaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (!request.FechaVencimiento.HasValue)
        {
            return Task.FromResult(
                Result<EntradaAgendaResponse>.Failure(
                    AgendaErrors.FechaVencimientoObligatoria
                )
            );
        }

        return CrearAsync(request, cancellationToken);
    }

    public async Task<Result<EntradaAgendaResponse>> ObtenerPorIdAsync(
        long entradaAgendaId,
        CancellationToken cancellationToken = default
    )
    {
        return await ResponderAsync(entradaAgendaId, cancellationToken);
    }

    public async Task<Result<EntradaAgendaResponse>> ActualizarAsync(
        long entradaAgendaId,
        GuardarEntradaAgendaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var entrada = await _agendaRepository.ObtenerPorIdAsync(
            entradaAgendaId,
            seguimiento: true,
            cancellationToken: cancellationToken
        );

        if (entrada is null)
        {
            return Result<EntradaAgendaResponse>.Failure(AgendaErrors.NoEncontrada);
        }

        // Una edición siempre afecta sólo esta ocurrencia.
        if (request.Recurrencia is not null)
        {
            return Result<EntradaAgendaResponse>.Failure(
                new Error("Agenda.RecurrenciaEdicion", "La recurrencia sólo puede definirse al crear una entrada.")
            );
        }

        var validacion = await ValidarReferenciasAsync(
            request,
            cancellationToken
        );

        if (validacion.IsFailure)
        {
            return Result<EntradaAgendaResponse>.Failure(validacion.Errors);
        }

        if (
            !request.FechaInicio.HasValue
            && (
                entrada.RecurrenciaAgendaId.HasValue
                || await _agendaRepository.FueGeneradaPorReglaAsync(
                    entradaAgendaId,
                    cancellationToken
                )
            )
        )
        {
            return Result<EntradaAgendaResponse>.Failure(AgendaErrors.SinFechaNoPermitida);
        }

        // Solo se rechaza quitarlo. Si ya faltaba, se puede editar sin tener que inventar una fecha.
        if (
            entrada.FechaVencimiento.HasValue
            && !request.FechaVencimiento.HasValue
            && await _agendaRepository.FueGeneradaPorReglaAsync(
                entradaAgendaId,
                cancellationToken
            )
        )
        {
            return Result<EntradaAgendaResponse>.Failure(
                AgendaErrors.VencimientoDeReglaObligatorio
            );
        }

        var ahora = DateTime.UtcNow;
        var teniaFecha = entrada.FechaInicio.HasValue;

        entrada.TipoEntradaAgendaId = request.TipoEntradaAgendaId;
        entrada.TipoEntrada = validacion.Value!;
        entrada.Titulo = request.Titulo.Trim();
        entrada.Descripcion = NormalizarOpcional(request.Descripcion);
        entrada.Prioridad = request.Prioridad;
        entrada.Clase = request.Clase ?? entrada.Clase;
        entrada.FechaInicio = request.FechaInicio;
        entrada.HoraInicio = request.HoraInicio;
        entrada.FechaFin = request.FechaFin;
        entrada.HoraFin = request.HoraFin;
        entrada.FechaVencimiento = request.FechaVencimiento;
        entrada.HoraVencimiento = request.HoraVencimiento;
        entrada.FechaModificacion = ahora;
        entrada.UsuarioModificacion = _currentUser.Usuario;

        ReemplazarRelaciones(entrada, request);

        if (teniaFecha != entrada.FechaInicio.HasValue)
        {
            await AjustarAvisosPorCambioDeFechaAsync(
                entrada,
                validacion.Value!,
                ahora,
                cancellationToken
            );
        }

        await _agendaRepository.GuardarCambiosAsync(cancellationToken);

        return await ResponderAsync(entrada.EntradaAgendaId, cancellationToken);
    }

    // Una edición común no toca los avisos. Estos son los dos únicos casos que sí:
    // - Se asigna la primera fecha: se crean los avisos de la categoría, como en el alta.
    // - Se quita la fecha: se dan de baja los avisos sin atender, incluidos los agregados a
    //   mano, porque todos se calcularon desde una fecha que ya no existe.
    private async Task AjustarAvisosPorCambioDeFechaAsync(
        EntradaAgenda entrada,
        TipoEntradaAgenda tipo,
        DateTime ahora,
        CancellationToken cancellationToken
    )
    {
        await _agendaRepository.CargarRecordatoriosAsync(entrada, cancellationToken);

        if (entrada.FechaInicio.HasValue)
        {
            RecordatoriosAgendaFactory.AgregarPredeterminadosDeTipo(
                entrada,
                tipo.RecordatoriosPredeterminados,
                ahora,
                _currentUser.Usuario
            );
            return;
        }

        foreach (var aviso in entrada.Recordatorios.Where(x => x.Activo && !x.Atendido))
        {
            aviso.Activo = false;
            aviso.FechaModificacion = ahora;
            aviso.UsuarioModificacion = _currentUser.Usuario;
        }
    }

    public async Task<PagedResponse<EntradaAgendaListadoResponse>> BuscarAsync(
        BuscarAgendaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var entradas = await _agendaRepository.BuscarAsync(
            request,
            cancellationToken
        );

        var totalItems = await _agendaRepository.ContarAsync(
            request,
            cancellationToken
        );

        var responsableIds = entradas
            .SelectMany(x => x.Responsables)
            .Select(x => x.UsuarioId)
            .Distinct()
            .ToArray();

        var nombresResponsables = await _agendaRepository.ObtenerNombresUsuariosAsync(
            responsableIds,
            cancellationToken
        );

        var retiradas = await _agendaRepository.ObtenerRetiradasDeCobroAsync(
            entradas.Select(x => x.EntradaAgendaId).ToArray(),
            cancellationToken
        );

        var generadas = await _agendaRepository.ObtenerGeneradasPorReglaAsync(
            entradas.Select(x => x.EntradaAgendaId).ToArray(),
            cancellationToken
        );

        return new PagedResponse<EntradaAgendaListadoResponse>
        {
            Items = entradas
                .Select(x => EntradaAgendaMapper.MapearListado(
                    x,
                    nombresResponsables,
                    retiradas.Contains(x.EntradaAgendaId),
                    generadas.ContainsKey(x.EntradaAgendaId)
                ))
                .ToArray(),
            Page = request.Page,
            PageSize = request.PageSize,
            TotalItems = totalItems,
        };
    }

    public async Task<Result<EntradaAgendaResponse>> CambiarEstadoAsync(
        long entradaAgendaId,
        CambiarEstadoAgendaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        // Bloquea la entrada antes de leerla: la transición se valida sobre el estado
        // vigente aunque otra solicitud (por ejemplo, un retiro de cobro) lo esté cambiando.
        await using var transaccion = await _agendaRepository.IniciarCambioEstadoAsync(
            entradaAgendaId,
            cancellationToken
        );

        var entrada = await _agendaRepository.ObtenerPorIdAsync(
            entradaAgendaId,
            seguimiento: true,
            cancellationToken: cancellationToken
        );

        if (entrada is null)
        {
            return Result<EntradaAgendaResponse>.Failure(AgendaErrors.NoEncontrada);
        }

        // Después del bloqueo: incluye un retiro confirmado durante la espera.
        var retiradas = await _agendaRepository.ObtenerRetiradasDeCobroAsync(
            new[] { entradaAgendaId },
            cancellationToken
        );

        var error = CambioEstadoAgenda.Aplicar(
            entrada,
            request.Estado,
            retiradas.Contains(entradaAgendaId),
            DateTime.UtcNow,
            _currentUser.Usuario
        );

        if (error is not null)
        {
            return Result<EntradaAgendaResponse>.Failure(error);
        }

        await _agendaRepository.GuardarCambiosAsync(cancellationToken);
        await transaccion.ConfirmarAsync(cancellationToken);

        return await ResponderAsync(entrada.EntradaAgendaId, cancellationToken);
    }

    // Posponer: cambia la fecha y deja la entrada en Pendiente. Qué fecha se mueve:
    // - Con vencimiento y clase Vencimiento (o sin clase): el vencimiento. Inicio y fin se
    //   desplazan los mismos días, para conservar la anticipación y la duración.
    // - En los demás casos: el inicio. El fin se desplaza igual (duración del evento) y el
    //   vencimiento no se mueve: si quedara antes del nuevo inicio, se rechaza.
    // - Sin fecha: se le asigna la fecha, sin horas, y se crean los avisos de la categoría.
    // La nueva fecha no puede ser anterior a hoy (Argentina) y tiene que ser posterior a la
    // que se cambia. Los avisos activos no vistos se desplazan los mismos días, con su hora
    // local y su origen; los vistos no se tocan. Editar no mueve avisos: esto es solo de Posponer.
    // No aplica a entradas generadas por una regla ni a seguimientos de cobro.
    public async Task<Result<EntradaAgendaResponse>> PosponerAsync(
        long entradaAgendaId,
        PosponerEntradaAgendaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        // Bloquea la entrada antes de leerla, como el cambio de estado y el retiro de cobro.
        await using var transaccion = await _agendaRepository.IniciarCambioEstadoAsync(
            entradaAgendaId,
            cancellationToken
        );

        var planificacion = await PlanificarPosponerAsync(entradaAgendaId, request.Fecha!.Value, cancellationToken);

        if (planificacion.IsFailure)
        {
            return Result<EntradaAgendaResponse>.Failure(planificacion.Errors);
        }

        var plan = planificacion.Value!;
        var entrada = plan.Entrada;
        var ahora = DateTime.UtcNow;

        // Misma validación de transición y auditoría que el cambio de estado.
        var error = CambioEstadoAgenda.Aplicar(
            entrada,
            EstadoEntradaAgenda.Pendiente,
            retiradaDeCobro: false,
            ahora,
            _currentUser.Usuario
        );

        if (error is not null)
        {
            return Result<EntradaAgendaResponse>.Failure(error);
        }

        entrada.FechaInicio = plan.FechaInicio;
        entrada.FechaFin = plan.FechaFin;
        entrada.FechaVencimiento = plan.FechaVencimiento;
        entrada.FechaModificacion = ahora;
        entrada.UsuarioModificacion = _currentUser.Usuario;

        foreach (var (aviso, fechaProgramadaUtc) in plan.AvisosAMover)
        {
            aviso.FechaProgramadaUtc = fechaProgramadaUtc;
            aviso.FechaModificacion = ahora;
            aviso.UsuarioModificacion = _currentUser.Usuario;
        }

        // Primera fecha: se crean los avisos de la categoría, como al editar.
        if (plan.Campo == CampoPospuestoAgenda.SinFecha)
        {
            RecordatoriosAgendaFactory.AgregarPredeterminadosDeTipo(
                entrada,
                plan.Tipo!.RecordatoriosPredeterminados,
                ahora,
                _currentUser.Usuario
            );
        }

        await _agendaRepository.GuardarCambiosAsync(cancellationToken);
        await transaccion.ConfirmarAsync(cancellationToken);

        return await ResponderAsync(entrada.EntradaAgendaId, cancellationToken);
    }

    // Mismas validaciones y cálculos que PosponerAsync, sin guardar nada.
    public async Task<Result<PosponerVistaPreviaResponse>> VistaPreviaPosponerAsync(
        long entradaAgendaId,
        PosponerEntradaAgendaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var planificacion = await PlanificarPosponerAsync(entradaAgendaId, request.Fecha!.Value, cancellationToken);

        if (planificacion.IsFailure)
        {
            return Result<PosponerVistaPreviaResponse>.Failure(planificacion.Errors);
        }

        var plan = planificacion.Value!;
        var ahora = DateTime.UtcNow;
        var aCrear = Array.Empty<DateTime>();

        if (plan.Campo == CampoPospuestoAgenda.SinFecha)
        {
            // Copia sin seguimiento: calcula los avisos que se crearían sin tocar la entrada.
            var simulada = new EntradaAgenda
            {
                FechaInicio = plan.FechaInicio,
                ZonaHoraria = plan.Entrada.ZonaHoraria,
            };
            RecordatoriosAgendaFactory.AgregarPredeterminadosDeTipo(
                simulada,
                plan.Tipo!.RecordatoriosPredeterminados,
                ahora,
                _currentUser.Usuario
            );
            aCrear = simulada.Recordatorios.Select(x => x.FechaProgramadaUtc).ToArray();
        }

        return Result<PosponerVistaPreviaResponse>.Success(new PosponerVistaPreviaResponse
        {
            Fecha = request.Fecha!.Value,
            Campo = plan.Campo,
            FechaInicio = plan.FechaInicio,
            FechaFin = plan.FechaFin,
            FechaVencimiento = plan.FechaVencimiento,
            AvisosAMover = plan.AvisosAMover.Count,
            AvisosACrear = aCrear.Length,
            AvisosEnElPasado = plan.AvisosAMover.Count(x => x.FechaProgramadaUtc <= ahora)
                + aCrear.Count(x => x <= ahora),
            AvisosVistosSinCambios = plan.AvisosVistos,
        });
    }

    private sealed record PlanPosponer(
        EntradaAgenda Entrada,
        CampoPospuestoAgenda Campo,
        DateOnly? FechaInicio,
        DateOnly? FechaFin,
        DateOnly? FechaVencimiento,
        IReadOnlyList<(RecordatorioAgenda Aviso, DateTime FechaProgramadaUtc)> AvisosAMover,
        int AvisosVistos,
        TipoEntradaAgenda? Tipo
    );

    private async Task<Result<PlanPosponer>> PlanificarPosponerAsync(
        long entradaAgendaId,
        DateOnly fecha,
        CancellationToken cancellationToken
    )
    {
        var entrada = await _agendaRepository.ObtenerPorIdAsync(
            entradaAgendaId,
            seguimiento: true,
            cancellationToken: cancellationToken
        );

        if (entrada is null)
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.NoEncontrada);
        }

        var ids = new[] { entradaAgendaId };

        // Después del bloqueo (en el POST): incluye un retiro confirmado durante la espera.
        if ((await _agendaRepository.ObtenerRetiradasDeCobroAsync(ids, cancellationToken)).Contains(entradaAgendaId))
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.SeguimientoRetiradoDeCobro);
        }

        var generadas = await _agendaRepository.ObtenerGeneradasPorReglaAsync(ids, cancellationToken);

        if (generadas.TryGetValue(entradaAgendaId, out var esCobro))
        {
            return Result<PlanPosponer>.Failure(
                esCobro ? AgendaErrors.PosponerSeguimientoCobro : AgendaErrors.PosponerGeneradaPorRegla
            );
        }

        if (!CriteriosAgenda.EstaAbierta(entrada.Estado))
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.PosponerEntradaCerrada);
        }

        var campo = !entrada.FechaInicio.HasValue
            ? CampoPospuestoAgenda.SinFecha
            : entrada.FechaVencimiento.HasValue && entrada.Clase is null or ClaseEntradaAgenda.Vencimiento
                ? CampoPospuestoAgenda.FechaVencimiento
                : CampoPospuestoAgenda.FechaInicio;
        DateOnly? actual = campo switch
        {
            CampoPospuestoAgenda.FechaVencimiento => entrada.FechaVencimiento,
            CampoPospuestoAgenda.FechaInicio => entrada.FechaInicio,
            _ => null,
        };

        if (fecha < CriteriosAgenda.Hoy(entrada.ZonaHoraria))
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.PosponerFechaPasada);
        }

        if (actual.HasValue && fecha <= actual.Value)
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.PosponerFechaNoPosterior);
        }

        var dias = actual.HasValue ? fecha.DayNumber - actual.Value.DayNumber : 0;
        DateOnly? inicio, fin, vencimiento;

        try
        {
            (inicio, fin, vencimiento) = campo switch
            {
                CampoPospuestoAgenda.SinFecha => (fecha, null, null),
                CampoPospuestoAgenda.FechaVencimiento => (
                    entrada.FechaInicio!.Value.AddDays(dias),
                    entrada.FechaFin?.AddDays(dias),
                    fecha
                ),
                _ => ((DateOnly?)fecha, entrada.FechaFin?.AddDays(dias), entrada.FechaVencimiento),
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.PosponerFechaFueraDeRango);
        }

        if (vencimiento.HasValue && vencimiento.Value < inicio)
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.PosponerPosteriorAlVencimiento);
        }

        await _agendaRepository.CargarRecordatoriosAsync(entrada, cancellationToken);
        var activos = entrada.Recordatorios.Where(x => x.Activo).ToArray();
        var vistos = activos.Where(x => x.Atendido).ToArray();
        var zona = TimeZoneInfo.FindSystemTimeZoneById(entrada.ZonaHoraria);
        var aMover = new List<(RecordatorioAgenda, DateTime)>();

        try
        {
            foreach (var aviso in activos.Where(x => !x.Atendido).OrderBy(x => x.RecordatorioAgendaId))
            {
                // Mismo horario local, la misma cantidad de días después.
                var local = TimeZoneInfo.ConvertTimeFromUtc(aviso.FechaProgramadaUtc, zona).AddDays(dias);
                aMover.Add((aviso, TimeZoneInfo.ConvertTimeToUtc(
                    DateTime.SpecifyKind(local, DateTimeKind.Unspecified),
                    zona
                )));
            }
        }
        catch (ArgumentException)
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.PosponerFechaFueraDeRango);
        }

        // Un aviso activo por entrada y fecha, igual que al reprogramar. Los no vistos se
        // desplazan todos juntos, así que solo pueden chocar con uno visto.
        if (aMover.Any(x => vistos.Any(v => v.FechaProgramadaUtc == x.Item2)))
        {
            return Result<PlanPosponer>.Failure(AgendaErrors.RecordatorioDuplicado);
        }

        var tipo = campo == CampoPospuestoAgenda.SinFecha
            ? await _agendaRepository.ObtenerTipoPorIdAsync(entrada.TipoEntradaAgendaId, cancellationToken)
            : null;

        return Result<PlanPosponer>.Success(new PlanPosponer(
            entrada, campo, inicio, fin, vencimiento, aMover, vistos.Length, tipo
        ));
    }

    private async Task<Result<EntradaAgendaResponse>> ResponderAsync(
        long entradaAgendaId,
        CancellationToken cancellationToken
    )
    {
        var response = await EntradaAgendaMapper.ObtenerDetalleAsync(
            _agendaRepository,
            entradaAgendaId,
            cancellationToken
        );

        return response is null
            ? Result<EntradaAgendaResponse>.Failure(AgendaErrors.NoEncontrada)
            : Result<EntradaAgendaResponse>.Success(response);
    }

    private async Task<Result<TipoEntradaAgenda>> ValidarReferenciasAsync(
        GuardarEntradaAgendaRequest request,
        CancellationToken cancellationToken
    )
    {
        var tipo = await _agendaRepository.ObtenerTipoPorIdAsync(
            request.TipoEntradaAgendaId,
            cancellationToken
        );

        if (tipo is null || !tipo.Activo)
        {
            return Result<TipoEntradaAgenda>.Failure(
                AgendaErrors.TipoNoEncontradoOInactivo
            );
        }

        if (
            !await _agendaRepository.ExistenClientesActivosAsync(
                request.ClienteIds,
                cancellationToken
            )
        )
        {
            return Result<TipoEntradaAgenda>.Failure(
                AgendaErrors.ClienteNoEncontradoOInactivo
            );
        }

        if (
            !await _agendaRepository.ExistenCasosActivosAsync(
                request.CasoIds,
                cancellationToken
            )
        )
        {
            return Result<TipoEntradaAgenda>.Failure(
                AgendaErrors.CasoNoEncontradoOInactivo
            );
        }

        if (
            !await _agendaRepository.ExistenExpedientesActivosAsync(
                request.ExpedienteIds,
                cancellationToken
            )
        )
        {
            return Result<TipoEntradaAgenda>.Failure(
                AgendaErrors.ExpedienteNoEncontradoOInactivo
            );
        }

        if (
            !await _agendaRepository.ExistenUsuariosActivosAsync(
                request.ResponsableIds,
                cancellationToken
            )
        )
        {
            return Result<TipoEntradaAgenda>.Failure(
                AgendaErrors.ResponsableNoEncontradoOInactivo
            );
        }

        return Result<TipoEntradaAgenda>.Success(tipo);
    }

    private static void ReemplazarRelaciones(
        EntradaAgenda entrada,
        GuardarEntradaAgendaRequest request
    )
    {
        var clienteIds = request.ClienteIds.ToHashSet();
        var clientesEliminados = entrada.Clientes
            .Where(x => !clienteIds.Contains(x.ClienteId))
            .ToArray();

        foreach (var relacion in clientesEliminados)
        {
            entrada.Clientes.Remove(relacion);
        }

        var clientesExistentes = entrada.Clientes
            .Select(x => x.ClienteId)
            .ToHashSet();

        foreach (var clienteId in clienteIds.Where(id => !clientesExistentes.Contains(id)))
        {
            entrada.Clientes.Add(
                new EntradaAgendaCliente { ClienteId = clienteId }
            );
        }

        var casoIds = request.CasoIds.ToHashSet();
        var casosEliminados = entrada.Casos
            .Where(x => !casoIds.Contains(x.CasoId))
            .ToArray();

        foreach (var relacion in casosEliminados)
        {
            entrada.Casos.Remove(relacion);
        }

        var casosExistentes = entrada.Casos
            .Select(x => x.CasoId)
            .ToHashSet();

        foreach (var casoId in casoIds.Where(id => !casosExistentes.Contains(id)))
        {
            entrada.Casos.Add(
                new EntradaAgendaCaso { CasoId = casoId }
            );
        }

        var expedienteIds = request.ExpedienteIds.ToHashSet();
        var expedientesEliminados = entrada.Expedientes
            .Where(x => !expedienteIds.Contains(x.ExpedienteId))
            .ToArray();

        foreach (var relacion in expedientesEliminados)
        {
            entrada.Expedientes.Remove(relacion);
        }

        var expedientesExistentes = entrada.Expedientes
            .Select(x => x.ExpedienteId)
            .ToHashSet();

        foreach (
            var expedienteId in expedienteIds.Where(
                id => !expedientesExistentes.Contains(id)
            )
        )
        {
            entrada.Expedientes.Add(
                new EntradaAgendaExpediente { ExpedienteId = expedienteId }
            );
        }

        var responsableIds = request.ResponsableIds.ToHashSet();
        var responsablesEliminados = entrada.Responsables
            .Where(x => !responsableIds.Contains(x.UsuarioId))
            .ToArray();

        foreach (var relacion in responsablesEliminados)
        {
            entrada.Responsables.Remove(relacion);
        }

        var responsablesExistentes = entrada.Responsables
            .Select(x => x.UsuarioId)
            .ToHashSet();

        foreach (
            var usuarioId in responsableIds.Where(
                id => !responsablesExistentes.Contains(id)
            )
        )
        {
            entrada.Responsables.Add(
                new EntradaAgendaResponsable { UsuarioId = usuarioId }
            );
        }
    }

    private static string? NormalizarOpcional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static List<DateOnly> GenerarFechas(DateOnly inicio, RecurrenciaEntradaRequest regla)
    {
        var fechas = new List<DateOnly>(regla.CantidadOcurrencias);
        for (var i = 0; i < regla.CantidadOcurrencias; i++)
        {
            var salto = checked(i * regla.Intervalo);
            var fecha = regla.Frecuencia switch
            {
                FrecuenciaRecurrenciaAgenda.Diaria => inicio.AddDays(salto),
                FrecuenciaRecurrenciaAgenda.Semanal => inicio.AddDays(checked(salto * 7)),
                FrecuenciaRecurrenciaAgenda.Mensual => FechaMes(inicio, salto),
                FrecuenciaRecurrenciaAgenda.Anual => FechaMes(inicio, checked(salto * 12)),
                _ => throw new ArgumentOutOfRangeException(nameof(regla.Frecuencia)),
            };
            fechas.Add(fecha);
        }
        return fechas;
    }

    private static DateOnly FechaMes(DateOnly inicio, int meses)
    {
        var primerDia = new DateOnly(inicio.Year, inicio.Month, 1).AddMonths(meses);
        return new DateOnly(primerDia.Year, primerDia.Month,
            Math.Min(inicio.Day, DateTime.DaysInMonth(primerDia.Year, primerDia.Month)));
    }
}
