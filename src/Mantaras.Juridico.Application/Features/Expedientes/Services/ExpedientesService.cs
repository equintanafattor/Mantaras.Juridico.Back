using Mantaras.Juridico.Application.Common.Exceptions;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Cobro.Services;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Juzgados.Common;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Expedientes.Services;

public sealed class ExpedientesService : IExpedientesService
{
    private readonly IExpedienteRepository _expedienteRepository;
    private readonly ICasoRepository _casoRepository;
    private readonly IJuzgadoRepository _juzgadoRepository;
    private readonly IReglasVencimientoService _reglasVencimientoService;
    private readonly ICurrentUserService _currentUser;

    public ExpedientesService(
        IExpedienteRepository expedienteRepository,
        ICasoRepository casoRepository,
        IJuzgadoRepository juzgadoRepository,
        IReglasVencimientoService reglasVencimientoService,
        ICurrentUserService currentUser
    )
    {
        _expedienteRepository = expedienteRepository;
        _casoRepository = casoRepository;
        _juzgadoRepository = juzgadoRepository;
        _reglasVencimientoService = reglasVencimientoService;
        _currentUser = currentUser;
    }

    public async Task<Result<ExpedienteResponse>> CrearAsync(
        CrearExpedienteRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var casoIds = request.CasoIds.Distinct().ToArray();
        var casos = await _casoRepository.ObtenerActivosPorIdsAsync(
            casoIds,
            cancellationToken
        );

        if (casos.Count != casoIds.Length)
        {
            return Result<ExpedienteResponse>.Failure(
                ExpedienteErrors.CasoNoEncontradoOInactivo
            );
        }

        if (
            request.TipoExpediente == TipoExpediente.Principal
            && await _expedienteRepository.ExistePrincipalAsync(
                casoIds,
                cancellationToken: cancellationToken
            )
        )
        {
            return Result<ExpedienteResponse>.Failure(
                ExpedienteErrors.PrincipalDuplicado
            );
        }

        var padreResult = await ResolverPadreAsync(
            request.ExpedientePadreId,
            null,
            cancellationToken
        );

        if (padreResult.Error is { } error)
        {
            return Result<ExpedienteResponse>.Failure(error);
        }

        if (
            padreResult.Padre is not null
            && !padreResult.Padre.Casos.Any(x => casoIds.Contains(x.CasoId))
        )
        {
            return Result<ExpedienteResponse>.Failure(ExpedienteErrors.PadreDeOtroCaso);
        }

        var juzgadoResult = await AsignacionJuzgado.ResolverAsync(
            _juzgadoRepository,
            request.JuzgadoId,
            null,
            cancellationToken
        );

        if (juzgadoResult.Error is { } errorJuzgado)
        {
            return Result<ExpedienteResponse>.Failure(errorJuzgado);
        }

        var expediente = new Expediente
        {
            ExpedientePadreId = padreResult.Padre?.ExpedienteId,
            TipoExpediente = request.TipoExpediente,
            NumeroExpediente = NormalizarOpcional(request.NumeroExpediente),
            Caratula = request.Caratula.Trim(),
            JuzgadoId = juzgadoResult.Juzgado?.JuzgadoId,
            Juzgado = juzgadoResult.Juzgado,
            FechaInicio = request.FechaInicio,
            EstadoLegal = NormalizarOpcional(request.EstadoLegal),
            TipoTramite = NormalizarOpcional(request.TipoTramite),
            ExpedientePadre = padreResult.Padre,
            FechaCreacion = DateTime.UtcNow,
            UsuarioCreacion = _currentUser.Usuario,
            Activo = true,
        };

        foreach (var caso in casos)
        {
            expediente.Casos.Add(
                new CasoExpediente
                {
                    CasoId = caso.CasoId,
                    Caso = caso,
                    Expediente = expediente,
                }
            );
        }

        await _expedienteRepository.AgregarAsync(expediente, cancellationToken);
        await _expedienteRepository.GuardarCambiosAsync(cancellationToken);

        return Result<ExpedienteResponse>.Success(MapearResponse(expediente));
    }

    public async Task<Result<ExpedienteDetalleResponse>> ObtenerPorIdAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        var expediente = await _expedienteRepository.ObtenerDetallePorIdAsync(
            expedienteId,
            cancellationToken
        );

        return expediente is null
            ? Result<ExpedienteDetalleResponse>.Failure(ExpedienteErrors.NoEncontrado)
            : Result<ExpedienteDetalleResponse>.Success(MapearDetalleResponse(expediente));
    }

    public async Task<PagedResponse<ExpedienteListadoResponse>> BuscarAsync(
        BuscarExpedientesRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var expedientes = await _expedienteRepository.BuscarAsync(
            request.CasoId,
            request.JuzgadoId,
            request.Busqueda,
            request.SoloActivos,
            request.Page,
            request.PageSize,
            cancellationToken
        );

        var totalItems = await _expedienteRepository.ContarAsync(
            request.CasoId,
            request.JuzgadoId,
            request.Busqueda,
            request.SoloActivos,
            cancellationToken
        );

        return new PagedResponse<ExpedienteListadoResponse>
        {
            Items = expedientes
                .Select(expediente =>
                {
                    var item = Mapear<ExpedienteListadoResponse>(expediente);
                    (item.Clientes, item.ClientePrincipalId) =
                        ClientesExpedienteCobro.Resolver(expediente);
                    return item;
                })
                .ToArray(),
            Page = request.Page,
            PageSize = request.PageSize,
            TotalItems = totalItems,
        };
    }

    public async Task<Result<ExpedienteResponse>> ActualizarAsync(
        long expedienteId,
        ActualizarExpedienteRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.EnvioCobro is null)
        {
            return await ActualizarUnaVezAsync(expedienteId, request, esReintento: false, cancellationToken);
        }

        // Contrato anterior: el envío se registra al guardar el judicial. El bloqueo del judicial
        // serializa los guardados con envío; el reintento cubre el índice único de la generación.
        try
        {
            return await ActualizarConEnvioAsync(expedienteId, request, esReintento: false, cancellationToken);
        }
        catch (RegistroConcurrenteException)
        {
            _expedienteRepository.DescartarCambios();
            return await ActualizarConEnvioAsync(expedienteId, request, esReintento: true, cancellationToken);
        }
    }

    private async Task<Result<ExpedienteResponse>> ActualizarConEnvioAsync(
        long expedienteId,
        ActualizarExpedienteRequest request,
        bool esReintento,
        CancellationToken cancellationToken
    )
    {
        await using var transaccion = await _expedienteRepository.IniciarRegistroCobroAsync(
            expedienteId,
            cancellationToken
        );

        var result = await ActualizarUnaVezAsync(expedienteId, request, esReintento, cancellationToken);

        if (result.IsSuccess)
        {
            await transaccion.ConfirmarAsync(cancellationToken);
        }

        return result;
    }

    private async Task<Result<ExpedienteResponse>> ActualizarUnaVezAsync(
        long expedienteId,
        ActualizarExpedienteRequest request,
        bool esReintento,
        CancellationToken cancellationToken
    )
    {
        var expediente = await _expedienteRepository.ObtenerPorIdAsync(
            expedienteId,
            cancellationToken
        );

        if (expediente is null)
        {
            return Result<ExpedienteResponse>.Failure(ExpedienteErrors.NoEncontrado);
        }

        var casoIds = request.CasoIds.Distinct().ToArray();
        var casos = await _casoRepository.ObtenerActivosPorIdsAsync(
            casoIds,
            cancellationToken
        );

        if (casos.Count != casoIds.Length)
        {
            return Result<ExpedienteResponse>.Failure(
                ExpedienteErrors.CasoNoEncontradoOInactivo
            );
        }

        if (
            request.TipoExpediente == TipoExpediente.Principal
            && await _expedienteRepository.ExistePrincipalAsync(
                casoIds,
                expedienteId,
                cancellationToken
            )
        )
        {
            return Result<ExpedienteResponse>.Failure(
                ExpedienteErrors.PrincipalDuplicado
            );
        }

        if (request.ExpedientePadreId == expedienteId)
        {
            return Result<ExpedienteResponse>.Failure(
                ExpedienteErrors.PadreEsMismoExpediente
            );
        }

        var padreResult = await ResolverPadreAsync(
            request.ExpedientePadreId,
            expedienteId,
            cancellationToken
        );

        if (padreResult.Error is { } error)
        {
            return Result<ExpedienteResponse>.Failure(error);
        }

        if (
            padreResult.Padre is not null
            && !padreResult.Padre.Casos.Any(x => casoIds.Contains(x.CasoId))
        )
        {
            return Result<ExpedienteResponse>.Failure(ExpedienteErrors.PadreDeOtroCaso);
        }

        var juzgadoId = request.JuzgadoIdInformado
            ? request.JuzgadoId
            : expediente.JuzgadoId;

        var juzgadoResult = await AsignacionJuzgado.ResolverAsync(
            _juzgadoRepository,
            juzgadoId,
            expediente.JuzgadoId,
            cancellationToken
        );

        if (juzgadoResult.Error is { } errorJuzgado)
        {
            return Result<ExpedienteResponse>.Failure(errorJuzgado);
        }

        expediente.ExpedientePadreId = padreResult.Padre?.ExpedienteId;
        expediente.ExpedientePadre = padreResult.Padre;
        expediente.TipoExpediente = request.TipoExpediente;
        expediente.NumeroExpediente = NormalizarOpcional(request.NumeroExpediente);
        expediente.Caratula = request.Caratula.Trim();
        expediente.JuzgadoId = juzgadoResult.Juzgado?.JuzgadoId;
        expediente.Juzgado = juzgadoResult.Juzgado;
        expediente.FechaInicio = request.FechaInicio;
        expediente.EstadoLegal = NormalizarOpcional(request.EstadoLegal);
        expediente.TipoTramite = NormalizarOpcional(request.TipoTramite);
        expediente.FechaModificacion = DateTime.UtcNow;
        expediente.UsuarioModificacion = _currentUser.Usuario;

        var solicitados = casos.ToDictionary(x => x.CasoId);
        var eliminados = expediente.Casos
            .Where(x => !solicitados.ContainsKey(x.CasoId))
            .ToArray();

        foreach (var relacion in eliminados)
        {
            expediente.Casos.Remove(relacion);
        }

        var existentes = expediente.Casos.Select(x => x.CasoId).ToHashSet();

        foreach (var caso in casos.Where(x => !existentes.Contains(x.CasoId)))
        {
            expediente.Casos.Add(
                new CasoExpediente
                {
                    CasoId = caso.CasoId,
                    ExpedienteId = expediente.ExpedienteId,
                    Caso = caso,
                    Expediente = expediente,
                }
            );
        }

        foreach (var relacion in expediente.Casos)
        {
            relacion.Caso = solicitados[relacion.CasoId];
        }

        var errorEnvioCobro = await RegistrarEnvioCobroAsync(
            expediente,
            request.EnvioCobro,
            esReintento,
            cancellationToken
        );

        if (errorEnvioCobro is not null)
        {
            return Result<ExpedienteResponse>.Failure(errorEnvioCobro);
        }

        await _expedienteRepository.GuardarCambiosAsync(cancellationToken);

        return Result<ExpedienteResponse>.Success(MapearResponse(expediente));
    }

    // ---- Contrato anterior de cobro por judicial. Ver docs/cobro-rutas-anteriores.md ----

    public async Task<PagedResponse<ExpedienteCobroResponse>> BuscarCobroAsync(
        BuscarExpedientesCobroRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var fechaActual = CriteriosAgenda.Hoy();
        var expedientes = await _expedienteRepository.BuscarCobroAsync(
            request.Busqueda,
            request.SoloActivos,
            request.SeguimientoVencido,
            request.IncluirRetirados,
            fechaActual,
            request.Page,
            request.PageSize,
            cancellationToken
        );

        var totalItems = await _expedienteRepository.ContarCobroAsync(
            request.Busqueda,
            request.SoloActivos,
            request.SeguimientoVencido,
            request.IncluirRetirados,
            fechaActual,
            cancellationToken
        );

        return new PagedResponse<ExpedienteCobroResponse>
        {
            Items = expedientes
                .Select(expediente =>
                {
                    var (clientes, clientePrincipalId) =
                        ClientesExpedienteCobro.Resolver(expediente);

                    return new ExpedienteCobroResponse
                    {
                        ExpedienteId = expediente.ExpedienteId,
                        Casos = MapearCasos(expediente),
                        Clientes = clientes,
                        ClientePrincipalId = clientePrincipalId,
                        TipoExpediente = expediente.TipoExpediente,
                        NumeroExpediente = expediente.NumeroExpediente,
                        Caratula = expediente.Caratula,
                        JuzgadoId = expediente.JuzgadoId,
                        JuzgadoNombre = expediente.Juzgado?.Nombre,
                        JuzgadoActivo = expediente.Juzgado?.Activo,
                        EstadoLegal = expediente.EstadoLegal,
                        Activo = expediente.Activo,
                        EnvioCobro = MapearEnvioCobro(expediente, fechaActual)!,
                    };
                })
                .ToArray(),
            Page = request.Page,
            PageSize = request.PageSize,
            TotalItems = totalItems,
        };
    }

    public async Task<Result<EnvioCobroResponse>> QuitarDeCobroAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        await using var transaccion = await _expedienteRepository.IniciarRetiroCobroAsync(
            expedienteId,
            cancellationToken
        );

        var expediente = await _expedienteRepository.ObtenerPorIdAsync(
            expedienteId,
            cancellationToken
        );

        if (expediente is null)
        {
            return Result<EnvioCobroResponse>.Failure(ExpedienteErrors.NoEncontrado);
        }

        if (expediente.EnviosCobro.Count == 0)
        {
            return Result<EnvioCobroResponse>.Failure(ExpedienteErrors.EnvioCobroNoRegistrado);
        }

        // Quitar el judicial de cobro retira su único envío vigente. Con más de uno (solo posible con
        // el circuito nuevo) no se decide por el usuario: se rechaza sin tocar nada. Sin ninguno
        // vigente es una repetición: devuelve el envío sin tocar nada.
        var vigentes = expediente.EnviosCobro.Where(x => x.Vigente).ToArray();

        if (vigentes.Length > 1)
        {
            return Result<EnvioCobroResponse>.Failure(ExpedienteErrors.QuitarDeCobroVariosEnvios);
        }

        if (vigentes.Length == 1)
        {
            // PostgreSQL guarda microsegundos: así la respuesta coincide con las consultas.
            var ahora = DateTime.UtcNow;
            ahora = new DateTime(ahora.Ticks - ahora.Ticks % 10, DateTimeKind.Utc);

            foreach (var envio in vigentes)
            {
                var entrada = envio.AgendaGeneracionRegla.EntradaAgenda;

                if (CriteriosAgenda.EstaAbierta(entrada.Estado))
                {
                    var error = CambioEstadoAgenda.Aplicar(
                        entrada,
                        EstadoEntradaAgenda.Cancelada,
                        retiradaDeCobro: false,
                        ahora,
                        _currentUser.Usuario
                    );

                    if (error is not null)
                    {
                        return Result<EnvioCobroResponse>.Failure(error);
                    }
                }

                envio.FechaRetiro = ahora;
                envio.UsuarioRetiro = _currentUser.Usuario;
                envio.FechaModificacion = ahora;
                envio.UsuarioModificacion = _currentUser.Usuario;
            }

            await _expedienteRepository.GuardarCambiosAsync(cancellationToken);
            await transaccion.ConfirmarAsync(cancellationToken);
        }

        return Result<EnvioCobroResponse>.Success(MapearEnvioCobro(expediente, CriteriosAgenda.Hoy())!);
    }

    // Registro por PUT con envioCobro (contrato anterior). Un judicial tiene un envío para este
    // contrato: si ya tiene uno (vigente o no) con los mismos datos, no hace nada; con otros datos,
    // EnvioCobroYaRegistrado. El envío nuevo se atribuye solo si el administrativo es inequívoco:
    // el único SENTENCIA JUDICIAL vinculado o, si no hay ninguno, el único administrativo vinculado.
    // Si no, EnvioCobroAdministrativoAmbiguo (la migración ya atribuyó los históricos).
    private async Task<Error?> RegistrarEnvioCobroAsync(
        Expediente expediente,
        RegistrarEnvioCobroRequest? solicitud,
        bool esReintento,
        CancellationToken cancellationToken
    )
    {
        if (solicitud is null)
        {
            return null;
        }

        var actual = EnvioDelContratoAnterior(expediente);

        if (actual is not null)
        {
            return actual.TipoDocumento == solicitud.TipoDocumento
                && actual.FechaEnvio == solicitud.FechaEnvio
                    ? null
                    : ExpedienteErrors.EnvioCobroYaRegistrado;
        }

        if (!expediente.Activo)
        {
            return ExpedienteErrors.EnvioCobroExpedienteInactivo;
        }

        var casos = expediente.Casos.Select(x => x.Caso).ToArray();

        if (casos.Length == 0)
        {
            return ExpedienteErrors.EnvioCobroSinAdministrativo;
        }

        var sentencias = casos
            .Where(x => x.TipoExpedienteAdministrativo?.Codigo == TipoExpedienteAdministrativo.CodigoSentenciaJudicial)
            .ToArray();
        var candidatos = sentencias.Length > 0 ? sentencias : casos;

        if (candidatos.Length > 1)
        {
            return ExpedienteErrors.EnvioCobroAdministrativoAmbiguo;
        }

        var caso = candidatos[0];

        var clave = $"cobro-judicial:{expediente.ExpedienteId}:{(int)solicitud.TipoDocumento}:{solicitud.FechaEnvio:yyyy-MM-dd}";
        var generacionResult = await _reglasVencimientoService
            .PrepararAplicacionPorCodigoAsync(
                ReglaVencimiento.CodigoSeguimientoCobroJudicial,
                new AplicarReglaVencimientoRequest
                {
                    FechaBase = solicitud.FechaEnvio,
                    OrigenFechaBase = OrigenFechaBaseAgenda.ExpedienteJudicial,
                    ExpedienteOrigenId = expediente.ExpedienteId,
                    ClaveIdempotencia = clave,
                    CasoIds = expediente.Casos.Select(x => x.CasoId).ToArray(),
                },
                cancellationToken: cancellationToken
            );

        if (generacionResult.IsFailure)
        {
            return generacionResult.Errors.First();
        }

        var generacion = generacionResult.Value!;

        // Una generación persistida con la misma clave pertenece a otro envío: en el primer
        // intento se trata como concurrencia y se relee; en el reintento ya es un error real.
        if (generacion.AgendaGeneracionReglaId != 0)
        {
            if (!esReintento)
            {
                throw new RegistroConcurrenteException("cobro-judicial:generacion-existente", null);
            }

            return ExpedienteErrors.SeguimientoCobroYaGenerado;
        }

        // El plazo es el de la regla al registrar: queda guardado como los envíos nuevos.
        var regla = generacion.ReglaVencimiento;
        var plazoConocido = regla.CantidadDias is >= 1 and <= 3650;

        expediente.EnviosCobro.Add(
            new EnvioCobroExpediente
            {
                ExpedienteId = expediente.ExpedienteId,
                Expediente = expediente,
                CasoId = caso.CasoId,
                Caso = caso,
                TipoDocumento = solicitud.TipoDocumento,
                FechaEnvio = solicitud.FechaEnvio,
                PlazoCantidad = plazoConocido ? regla.CantidadDias : null,
                PlazoTipoDias = !plazoConocido
                    ? null
                    : regla.TipoComputo == TipoComputoPlazo.DiasCorridos
                        ? TipoDiasPlazoCobro.Corridos
                        : TipoDiasPlazoCobro.Judiciales,
                ClaveSolicitud = clave,
                AgendaGeneracionRegla = generacion,
                FechaCreacion = DateTime.UtcNow,
                UsuarioCreacion = _currentUser.Usuario,
                Activo = true,
            }
        );

        return null;
    }

    public async Task<Result<VinculoCasoExpedienteResponse>> VincularCasoAsync(
        long casoId,
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await VincularCasoUnaVezAsync(casoId, expedienteId, cancellationToken);
        }
        catch (RegistroConcurrenteException)
        {
            // Un guardado simultáneo que no pasó por el bloqueo (por ejemplo, una edición
            // completa del judicial) creó el mismo vínculo: se relee y se informa que ya existía.
            _expedienteRepository.DescartarCambios();
            return await VincularCasoUnaVezAsync(casoId, expedienteId, cancellationToken);
        }
    }

    private async Task<Result<VinculoCasoExpedienteResponse>> VincularCasoUnaVezAsync(
        long casoId,
        long expedienteId,
        CancellationToken cancellationToken
    )
    {
        await using var transaccion = await _expedienteRepository.IniciarVinculoCasoAsync(
            casoId,
            cancellationToken
        );

        var expediente = await _expedienteRepository.ObtenerPorIdAsync(
            expedienteId,
            cancellationToken
        );

        if (expediente is null)
        {
            return Result<VinculoCasoExpedienteResponse>.Failure(ExpedienteErrors.NoEncontrado);
        }

        // Mismas validaciones que la edición completa del judicial.
        var casos = await _casoRepository.ObtenerActivosPorIdsAsync(
            new[] { casoId },
            cancellationToken
        );

        var caso = casos.SingleOrDefault();

        if (caso is null)
        {
            return Result<VinculoCasoExpedienteResponse>.Failure(
                ExpedienteErrors.CasoNoEncontradoOInactivo
            );
        }

        if (expediente.Casos.Any(x => x.CasoId == casoId))
        {
            return Result<VinculoCasoExpedienteResponse>.Success(
                MapearVinculo(casoId, expediente, creado: false)
            );
        }

        if (
            expediente.TipoExpediente == TipoExpediente.Principal
            && await _expedienteRepository.ExistePrincipalAsync(
                new[] { casoId },
                expedienteId,
                cancellationToken
            )
        )
        {
            return Result<VinculoCasoExpedienteResponse>.Failure(
                ExpedienteErrors.PrincipalDuplicado
            );
        }

        // Solo se inserta la fila del vínculo: los datos y la auditoría del judicial no cambian.
        expediente.Casos.Add(
            new CasoExpediente
            {
                CasoId = caso.CasoId,
                ExpedienteId = expediente.ExpedienteId,
                Caso = caso,
                Expediente = expediente,
            }
        );

        await _expedienteRepository.GuardarCambiosAsync(cancellationToken);
        await transaccion.ConfirmarAsync(cancellationToken);

        return Result<VinculoCasoExpedienteResponse>.Success(
            MapearVinculo(casoId, expediente, creado: true)
        );
    }

    private static VinculoCasoExpedienteResponse MapearVinculo(
        long casoId,
        Expediente expediente,
        bool creado
    ) =>
        new()
        {
            CasoId = casoId,
            ExpedienteId = expediente.ExpedienteId,
            Creado = creado,
            Expediente = MapearResponse(expediente),
        };

    public async Task<Result<bool>> DarDeBajaAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        var expediente = await _expedienteRepository.ObtenerPorIdAsync(
            expedienteId,
            cancellationToken
        );

        if (expediente is null)
        {
            return Result<bool>.Failure(ExpedienteErrors.NoEncontrado);
        }

        if (!expediente.Activo)
        {
            return Result<bool>.Success(true);
        }

        if (
            await _expedienteRepository.TieneDerivadosActivosAsync(
                expedienteId,
                cancellationToken
            )
        )
        {
            return Result<bool>.Failure(ExpedienteErrors.DerivadosActivos);
        }

        expediente.Activo = false;
        expediente.FechaModificacion = DateTime.UtcNow;
        expediente.UsuarioModificacion = _currentUser.Usuario;

        await _expedienteRepository.GuardarCambiosAsync(cancellationToken);

        return Result<bool>.Success(true);
    }

    public async Task<Result<bool>> RestaurarAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        var expediente = await _expedienteRepository.ObtenerPorIdAsync(
            expedienteId,
            cancellationToken
        );

        if (expediente is null)
        {
            return Result<bool>.Failure(ExpedienteErrors.NoEncontrado);
        }

        if (expediente.Activo)
        {
            return Result<bool>.Success(true);
        }

        if (expediente.Casos.Count == 0 || expediente.Casos.Any(x => !x.Caso.Activo))
        {
            return Result<bool>.Failure(
                ExpedienteErrors.CasoNoEncontradoOInactivo
            );
        }

        if (expediente.ExpedientePadreId.HasValue)
        {
            var padre = await _expedienteRepository.ObtenerPorIdAsync(
                expediente.ExpedientePadreId.Value,
                cancellationToken
            );

            if (padre is null || !padre.Activo)
            {
                return Result<bool>.Failure(
                    ExpedienteErrors.PadreNoEncontradoOInactivo
                );
            }

            var casoIds = expediente.Casos.Select(x => x.CasoId).ToHashSet();
            if (!padre.Casos.Any(x => casoIds.Contains(x.CasoId)))
            {
                return Result<bool>.Failure(ExpedienteErrors.PadreDeOtroCaso);
            }

        }

        expediente.Activo = true;
        expediente.FechaModificacion = DateTime.UtcNow;
        expediente.UsuarioModificacion = _currentUser.Usuario;

        await _expedienteRepository.GuardarCambiosAsync(cancellationToken);

        return Result<bool>.Success(true);
    }

    // envioCobro del contrato anterior (un solo envío por judicial). La lista completa está en
    // EnviosCobro del detalle.
    private static EnvioCobroExpediente? EnvioDelContratoAnterior(Expediente expediente)
    {
        // El vigente más reciente; si no hay, el último que dejó de estar vigente (retirado o anulado),
        // para que después de quitar de cobro se vea el envío recién retirado.
        var envios = EnvioCobroMapper.Ordenar(expediente.EnviosCobro.Where(x => x.Activo)).ToArray();
        return envios.FirstOrDefault(x => x.Vigente)
            ?? envios.OrderByDescending(x => x.FechaRetiro ?? x.FechaAnulacion).FirstOrDefault();
    }

    private static EnvioCobroResponse? MapearEnvioCobro(Expediente expediente, DateOnly fechaActual) =>
        EnvioDelContratoAnterior(expediente) is { } envio
            ? EnvioCobroMapper.MapearContratoAnterior(envio, fechaActual)
            : null;

    // Mismo criterio que el listado de cobro: algún envío vigente (no anulado ni retirado).
    private static bool EstaEnCobro(Expediente expediente) =>
        expediente.EnviosCobro.Any(x => x.Activo && x.Vigente);

    private async Task<(Expediente? Padre, Error? Error)> ResolverPadreAsync(
        long? expedientePadreId,
        long? expedienteId,
        CancellationToken cancellationToken
    )
    {
        if (!expedientePadreId.HasValue)
        {
            return (null, null);
        }

        var padre = await _expedienteRepository.ObtenerPorIdAsync(
            expedientePadreId.Value,
            cancellationToken
        );

        if (padre is null || !padre.Activo)
        {
            return (null, ExpedienteErrors.PadreNoEncontradoOInactivo);
        }

        if (
            expedienteId.HasValue
            && await ProduceCicloAsync(expedienteId.Value, padre, cancellationToken)
        )
        {
            return (null, ExpedienteErrors.JerarquiaCiclica);
        }

        return (padre, null);
    }

    private async Task<bool> ProduceCicloAsync(
        long expedienteId,
        Expediente expedientePadrePropuesto,
        CancellationToken cancellationToken
    )
    {
        var visitados = new HashSet<long>();
        Expediente? expedienteActual = expedientePadrePropuesto;

        while (expedienteActual is not null)
        {
            if (
                expedienteActual.ExpedienteId == expedienteId
                || !visitados.Add(expedienteActual.ExpedienteId)
            )
            {
                return true;
            }

            if (!expedienteActual.ExpedientePadreId.HasValue)
            {
                return false;
            }

            expedienteActual = await _expedienteRepository.ObtenerPorIdAsync(
                expedienteActual.ExpedientePadreId.Value,
                cancellationToken
            );
        }

        return false;
    }

    private static ExpedienteDetalleResponse MapearDetalleResponse(Expediente expediente)
    {
        return new ExpedienteDetalleResponse
        {
            ExpedienteId = expediente.ExpedienteId,
            Casos = MapearCasos(expediente),
            ExpedientePadreId = expediente.ExpedientePadreId,
            TipoExpediente = expediente.TipoExpediente,
            NumeroExpediente = expediente.NumeroExpediente,
            Caratula = expediente.Caratula,
            JuzgadoId = expediente.JuzgadoId,
            JuzgadoNombre = expediente.Juzgado?.Nombre,
            JuzgadoActivo = expediente.Juzgado?.Activo,
            FechaInicio = expediente.FechaInicio,
            EstadoLegal = expediente.EstadoLegal,
            TipoTramite = expediente.TipoTramite,
            EnvioCobro = MapearEnvioCobro(expediente, CriteriosAgenda.Hoy()),
            EnviosCobro = EnvioCobroMapper.Ordenar(expediente.EnviosCobro.Where(x => x.Activo))
                .Select(x => EnvioCobroMapper.Mapear(x, CriteriosAgenda.Hoy()))
                .ToArray(),
            EnCobro = EstaEnCobro(expediente),
            ExpedientePadre = expediente.ExpedientePadre is null
                ? null
                : MapearRelacionado(expediente.ExpedientePadre),
            ExpedientesDerivados = expediente.ExpedientesDerivados
                .OrderBy(x => x.FechaInicio)
                .ThenBy(x => x.Caratula)
                .Select(MapearRelacionado)
                .ToArray(),
            FechaCreacion = expediente.FechaCreacion,
            FechaModificacion = expediente.FechaModificacion,
            Activo = expediente.Activo,
        };
    }

    private static ExpedienteResponse MapearResponse(Expediente expediente) =>
        Mapear<ExpedienteResponse>(expediente);

    private static T Mapear<T>(Expediente expediente)
        where T : ExpedienteResponse, new()
    {
        return new T
        {
            ExpedienteId = expediente.ExpedienteId,
            Casos = MapearCasos(expediente),
            ExpedientePadreId = expediente.ExpedientePadreId,
            TipoExpediente = expediente.TipoExpediente,
            NumeroExpediente = expediente.NumeroExpediente,
            Caratula = expediente.Caratula,
            JuzgadoId = expediente.JuzgadoId,
            JuzgadoNombre = expediente.Juzgado?.Nombre,
            JuzgadoActivo = expediente.Juzgado?.Activo,
            FechaInicio = expediente.FechaInicio,
            EstadoLegal = expediente.EstadoLegal,
            TipoTramite = expediente.TipoTramite,
            EnvioCobro = MapearEnvioCobro(expediente, CriteriosAgenda.Hoy()),
            EnCobro = EstaEnCobro(expediente),
            FechaCreacion = expediente.FechaCreacion,
            FechaModificacion = expediente.FechaModificacion,
            Activo = expediente.Activo,
        };
    }

    private static IReadOnlyCollection<CasoExpedienteResponse> MapearCasos(
        Expediente expediente
    )
    {
        return expediente.Casos
            .OrderBy(x => x.Caso.Titulo)
            .ThenBy(x => x.CasoId)
            .Select(x => new CasoExpedienteResponse
            {
                CasoId = x.CasoId,
                Titulo = x.Caso.Titulo,
                NumeroExpedienteAnses = x.Caso.NumeroExpedienteAnses,
                NumeroBeneficio = x.Caso.NumeroBeneficio,
                TipoBeneficioId = x.Caso.TipoBeneficioId,
                TipoBeneficioNombre = x.Caso.TipoBeneficio?.Nombre,
                TipoBeneficioActivo = x.Caso.TipoBeneficio?.Activo,
                TipoExpedienteAdministrativoId = x.Caso.TipoExpedienteAdministrativoId,
                TipoExpedienteAdministrativoNombre = x.Caso.TipoExpedienteAdministrativo?.Nombre,
                EsSentenciaJudicial = x.Caso.TipoExpedienteAdministrativo?.Codigo
                    == TipoExpedienteAdministrativo.CodigoSentenciaJudicial,
                Activo = x.Caso.Activo,
            })
            .ToArray();
    }

    private static ExpedienteRelacionadoResponse MapearRelacionado(
        Expediente expediente
    )
    {
        return new ExpedienteRelacionadoResponse
        {
            ExpedienteId = expediente.ExpedienteId,
            TipoExpediente = expediente.TipoExpediente,
            NumeroExpediente = expediente.NumeroExpediente,
            Caratula = expediente.Caratula,
            Activo = expediente.Activo,
        };
    }

    private static string? NormalizarOpcional(string? valor)
    {
        return string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
    }
}
