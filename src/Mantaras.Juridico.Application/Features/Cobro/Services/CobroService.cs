using Mantaras.Juridico.Application.Common.Exceptions;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Casos.Requests;
using Mantaras.Juridico.Application.Features.Casos.Services;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Application.Features.Cobro.Services;

public sealed class CobroService : ICobroService
{
    private const int LargoMaximoTitulo = 300;

    private readonly ICobroRepository _cobroRepository;
    private readonly ICasosService _casosService;
    private readonly IExpedientesService _expedientesService;
    private readonly IReglasVencimientoService _reglasVencimientoService;
    private readonly ICurrentUserService _currentUser;

    public CobroService(
        ICobroRepository cobroRepository,
        ICasosService casosService,
        IExpedientesService expedientesService,
        IReglasVencimientoService reglasVencimientoService,
        ICurrentUserService currentUser
    )
    {
        _cobroRepository = cobroRepository;
        _casosService = casosService;
        _expedientesService = expedientesService;
        _reglasVencimientoService = reglasVencimientoService;
        _currentUser = currentUser;
    }

    public async Task<Result<BorradorAdministrativoCobroResponse>> ObtenerBorradorAsync(
        long expedienteId,
        CancellationToken cancellationToken = default
    )
    {
        var expediente = await _cobroRepository.ObtenerJudicialConAdministrativosAsync(
            expedienteId,
            cancellationToken
        );

        if (expediente is null)
        {
            return Result<BorradorAdministrativoCobroResponse>.Failure(CobroErrors.JudicialNoEncontrado);
        }

        var tipo = await _cobroRepository.ObtenerTipoSentenciaAsync(cancellationToken);

        if (tipo is null || !tipo.Activo)
        {
            return Result<BorradorAdministrativoCobroResponse>.Failure(CobroErrors.TipoSentenciaNoDisponible);
        }

        var existente = expediente.Casos
            .Where(x => x.Caso.Activo && EsSentencia(x.Caso))
            .Select(x => (long?)x.CasoId)
            .Min();

        // Los datos se toman de los administrativos que no son de cobro (el original).
        var origen = expediente.Casos
            .Select(x => x.Caso)
            .Where(x => x.Activo && !EsSentencia(x))
            .OrderBy(x => x.CasoId)
            .ToArray();

        var clientes = origen
            .SelectMany(caso => caso.Clientes)
            .Where(x => x.Cliente.Activo)
            .GroupBy(x => x.ClienteId)
            .Select(grupo =>
            {
                var primera = grupo.First();
                return new BorradorClienteCobroResponse
                {
                    ClienteId = grupo.Key,
                    NombreCompleto = $"{primera.Cliente.Apellido}, {primera.Cliente.Nombre}",
                    Dni = primera.Cliente.Dni,
                    Cuil = primera.Cliente.Cuil,
                    TipoParticipacion = primera.TipoParticipacion,
                    EsPrincipal = grupo.Any(x => x.EsPrincipal),
                };
            })
            .ToArray();

        // Un principal inequívoco: si hay un solo cliente, ese; si no, el único marcado principal.
        var principales = clientes.Length == 1 ? clientes : clientes.Where(x => x.EsPrincipal).ToArray();
        var principalId = principales.Length == 1 ? principales[0].ClienteId : (long?)null;

        foreach (var cliente in clientes)
        {
            cliente.EsPrincipal = cliente.ClienteId == principalId;
        }

        return Result<BorradorAdministrativoCobroResponse>.Success(
            new BorradorAdministrativoCobroResponse
            {
                ExpedienteId = expediente.ExpedienteId,
                AdministrativoCobroExistenteId = existente,
                TipoExpedienteAdministrativoId = tipo.TipoExpedienteAdministrativoId,
                TipoExpedienteAdministrativoNombre = tipo.Nombre,
                Titulo = expediente.Caratula.Length > LargoMaximoTitulo
                    ? expediente.Caratula[..LargoMaximoTitulo]
                    : expediente.Caratula,
                NumeroExpedienteAnses = Coincidente(origen.Select(x => x.NumeroExpedienteAnses)),
                NumeroBeneficio = Coincidente(origen.Select(x => x.NumeroBeneficio)),
                TipoBeneficioId = origen.Length > 0
                    && origen.All(x => x.TipoBeneficioId == origen[0].TipoBeneficioId)
                    && origen[0].TipoBeneficio is null or { Activo: true }
                        ? origen[0].TipoBeneficioId
                        : null,
                Clientes = clientes
                    .OrderByDescending(x => x.EsPrincipal)
                    .ThenBy(x => x.NombreCompleto)
                    .ThenBy(x => x.ClienteId)
                    .ToArray(),
            }
        );
    }

    public async Task<Result<AdministrativoCobroCreadoResponse>> CrearAdministrativoAsync(
        long expedienteId,
        CrearCasoRequest request,
        CancellationToken cancellationToken = default
    )
    {
        await using var transaccion = await _cobroRepository.IniciarAltaAdministrativoAsync(
            expedienteId,
            cancellationToken
        );

        var expediente = await _cobroRepository.ObtenerJudicialConAdministrativosAsync(
            expedienteId,
            cancellationToken
        );

        if (expediente is null)
        {
            return Result<AdministrativoCobroCreadoResponse>.Failure(CobroErrors.JudicialNoEncontrado);
        }

        if (!expediente.Activo)
        {
            return Result<AdministrativoCobroCreadoResponse>.Failure(CobroErrors.JudicialInactivo);
        }

        var tipo = await _cobroRepository.ObtenerTipoSentenciaAsync(cancellationToken);

        if (tipo is null || !tipo.Activo)
        {
            return Result<AdministrativoCobroCreadoResponse>.Failure(CobroErrors.TipoSentenciaNoDisponible);
        }

        if (
            request.TipoExpedienteAdministrativoId.HasValue
            && request.TipoExpedienteAdministrativoId != tipo.TipoExpedienteAdministrativoId
        )
        {
            return Result<AdministrativoCobroCreadoResponse>.Failure(CobroErrors.TipoAdministrativoNoPermitido);
        }

        // El bloqueo del judicial serializa las altas: un reintento o doble clic llega acá
        // después de confirmada la primera y la encuentra.
        var existente = await _cobroRepository.ObtenerAdministrativoCobroAsync(
            expedienteId,
            cancellationToken
        );

        if (existente.HasValue)
        {
            return Result<AdministrativoCobroCreadoResponse>.Failure(
                new AdministrativoCobroExistenteError(existente.Value)
            );
        }

        request.TipoExpedienteAdministrativoId = tipo.TipoExpedienteAdministrativoId;

        // Mismas validaciones y el mismo alta que POST /api/casos, dentro de esta transacción.
        var casoResult = await _casosService.CrearAsync(request, cancellationToken);

        if (casoResult.IsFailure)
        {
            return Result<AdministrativoCobroCreadoResponse>.Failure(casoResult.Errors.ToArray());
        }

        var caso = casoResult.Value!;

        await _cobroRepository.AgregarVinculoAsync(caso.CasoId, expedienteId, cancellationToken);
        await _cobroRepository.GuardarCambiosAsync(cancellationToken);
        await transaccion.ConfirmarAsync(cancellationToken);

        _cobroRepository.DescartarCambios();
        var judicial = await _expedientesService.ObtenerPorIdAsync(expedienteId, cancellationToken);

        return Result<AdministrativoCobroCreadoResponse>.Success(
            new AdministrativoCobroCreadoResponse
            {
                CasoId = caso.CasoId,
                Caso = caso,
                Expediente = judicial.Value!,
            }
        );
    }

    public async Task<Result<(EnvioCobroResponse Envio, bool Creado)>> RegistrarEnvioAsync(
        long casoId,
        RegistrarEnvioCobroAdministrativoRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await RegistrarEnvioUnaVezAsync(casoId, request, cancellationToken);
        }
        catch (RegistroConcurrenteException)
        {
            // Respaldo del bloqueo del administrativo: si un índice único rechazó el guardado
            // (misma clave), se relee y se responde con el envío ya registrado.
            _cobroRepository.DescartarCambios();
            return await RegistrarEnvioUnaVezAsync(casoId, request, cancellationToken);
        }
    }

    private async Task<Result<(EnvioCobroResponse Envio, bool Creado)>> RegistrarEnvioUnaVezAsync(
        long casoId,
        RegistrarEnvioCobroAdministrativoRequest request,
        CancellationToken cancellationToken
    )
    {
        var claveSolicitud = request.ClaveSolicitud.Trim();
        var fechaActual = CriteriosAgenda.Hoy();

        await using var transaccion = await _cobroRepository.IniciarRegistroEnvioAsync(
            casoId,
            cancellationToken
        );

        var caso = await _cobroRepository.ObtenerAdministrativoAsync(casoId, cancellationToken);

        if (caso is null)
        {
            return Result<(EnvioCobroResponse, bool)>.Failure(CobroErrors.AdministrativoNoEncontrado);
        }

        // Reintento: la misma clave devuelve el envío ya registrado, sin importar su estado actual.
        var registrado = await _cobroRepository.ObtenerEnvioPorClaveAsync(
            casoId,
            claveSolicitud,
            cancellationToken
        );

        if (registrado is not null)
        {
            return MismosDatos(registrado, request)
                ? Result<(EnvioCobroResponse, bool)>.Success(
                    (EnvioCobroMapper.Mapear(registrado, fechaActual), false)
                )
                : Result<(EnvioCobroResponse, bool)>.Failure(CobroErrors.ClaveSolicitudReutilizada);
        }

        if (!caso.Activo)
        {
            return Result<(EnvioCobroResponse, bool)>.Failure(CobroErrors.AdministrativoInactivo);
        }

        if (!EsSentencia(caso))
        {
            return Result<(EnvioCobroResponse, bool)>.Failure(CobroErrors.AdministrativoNoEsDeCobro);
        }

        var vinculo = caso.Expedientes.SingleOrDefault(x => x.ExpedienteId == request.ExpedienteId);

        if (vinculo is null)
        {
            return Result<(EnvioCobroResponse, bool)>.Failure(CobroErrors.JudicialNoVinculado);
        }

        if (!vinculo.Expediente.Activo)
        {
            return Result<(EnvioCobroResponse, bool)>.Failure(CobroErrors.JudicialInactivo);
        }

        var tipoComputo = request.TipoDias == TipoDiasPlazoCobro.Corridos
            ? TipoComputoPlazo.DiasCorridos
            : TipoComputoPlazo.DiasHabiles;
        var plazo = EnvioCobroMapper.DescribirPlazo(request.PlazoCantidad, request.TipoDias);

        var generacionResult = await _reglasVencimientoService.PrepararAplicacionPorCodigoAsync(
            ReglaVencimiento.CodigoSeguimientoCobroJudicial,
            new AplicarReglaVencimientoRequest
            {
                FechaBase = request.FechaEnvio,
                OrigenFechaBase = OrigenFechaBaseAgenda.ExpedienteJudicial,
                ExpedienteOrigenId = request.ExpedienteId,
                ClaveIdempotencia = $"cobro-administrativo:{casoId}:{claveSolicitud}",
                CasoIds = new[] { casoId },
            },
            new PlazoAplicacionRegla(
                request.PlazoCantidad,
                tipoComputo,
                $"Aviso interno a los {plazo} desde el envío {Documento(request.TipoDocumento)} de cobro."
            ),
            cancellationToken
        );

        if (generacionResult.IsFailure)
        {
            return Result<(EnvioCobroResponse, bool)>.Failure(generacionResult.Errors.ToArray());
        }

        var generacion = generacionResult.Value!;

        // La clave de la generación incluye la del envío: si ya existe sin envío, la registró una
        // solicitud que no terminó. Se trata como concurrencia y se relee.
        if (generacion.AgendaGeneracionReglaId != 0)
        {
            throw new RegistroConcurrenteException("cobro-administrativo:generacion-existente", null);
        }

        var ahora = DateTime.UtcNow;
        var envio = new EnvioCobroExpediente
        {
            CasoId = casoId,
            ExpedienteId = request.ExpedienteId,
            TipoDocumento = request.TipoDocumento,
            FechaEnvio = request.FechaEnvio,
            PlazoCantidad = request.PlazoCantidad,
            PlazoTipoDias = request.TipoDias,
            ClaveSolicitud = claveSolicitud,
            AgendaGeneracionRegla = generacion,
            FechaCreacion = ahora,
            UsuarioCreacion = _currentUser.Usuario,
            Activo = true,
        };

        await _cobroRepository.AgregarEnvioAsync(envio, cancellationToken);
        await _cobroRepository.GuardarCambiosAsync(cancellationToken);
        await transaccion.ConfirmarAsync(cancellationToken);

        return Result<(EnvioCobroResponse, bool)>.Success((EnvioCobroMapper.Mapear(envio, fechaActual), true));
    }

    public async Task<Result<EnvioCobroResponse>> AnularEnvioAsync(
        long envioCobroExpedienteId,
        AnularEnvioCobroRequest request,
        CancellationToken cancellationToken = default
    )
    {
        await using var transaccion = await _cobroRepository.IniciarAnulacionAsync(
            envioCobroExpedienteId,
            cancellationToken
        );

        var envio = await _cobroRepository.ObtenerEnvioAsync(envioCobroExpedienteId, cancellationToken);

        if (envio is null)
        {
            return Result<EnvioCobroResponse>.Failure(CobroErrors.EnvioNoEncontrado);
        }

        if (envio.FechaRetiro.HasValue)
        {
            return Result<EnvioCobroResponse>.Failure(CobroErrors.EnvioRetirado);
        }

        // Repetición: conserva la anulación original y no vuelve a tocar la entrada.
        if (!envio.FechaAnulacion.HasValue)
        {
            // PostgreSQL guarda microsegundos: así la respuesta coincide con las consultas.
            var ahora = DateTime.UtcNow;
            ahora = new DateTime(ahora.Ticks - ahora.Ticks % 10, DateTimeKind.Utc);

            var entrada = envio.AgendaGeneracionRegla.EntradaAgenda;

            // Los recordatorios se conservan, como al cancelar desde Agenda.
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

            envio.FechaAnulacion = ahora;
            envio.UsuarioAnulacion = _currentUser.Usuario;
            envio.MotivoAnulacion = string.IsNullOrWhiteSpace(request.Motivo) ? null : request.Motivo.Trim();
            envio.FechaModificacion = ahora;
            envio.UsuarioModificacion = _currentUser.Usuario;

            await _cobroRepository.GuardarCambiosAsync(cancellationToken);
            await transaccion.ConfirmarAsync(cancellationToken);
        }

        return Result<EnvioCobroResponse>.Success(EnvioCobroMapper.Mapear(envio, CriteriosAgenda.Hoy()));
    }

    public async Task<Result<IReadOnlyCollection<EnvioCobroResponse>>> ListarEnviosDeAdministrativoAsync(
        long casoId,
        CancellationToken cancellationToken = default
    )
    {
        if (!await _cobroRepository.ExisteAdministrativoAsync(casoId, cancellationToken))
        {
            return Result<IReadOnlyCollection<EnvioCobroResponse>>.Failure(CobroErrors.AdministrativoNoEncontrado);
        }

        var fechaActual = CriteriosAgenda.Hoy();
        var envios = await _cobroRepository.ListarEnviosDeAdministrativoAsync(casoId, cancellationToken);

        return Result<IReadOnlyCollection<EnvioCobroResponse>>.Success(
            EnvioCobroMapper.Ordenar(envios).Select(x => EnvioCobroMapper.Mapear(x, fechaActual)).ToArray()
        );
    }

    public async Task<PagedResponse<AdministrativoCobroResponse>> BuscarAsync(
        BuscarCobroRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var fechaActual = CriteriosAgenda.Hoy();
        var (casos, total) = await _cobroRepository.BuscarAsync(
            request.Busqueda,
            request.SoloActivos,
            request.SeguimientoVencido,
            request.IncluirHistoricos,
            fechaActual,
            request.Page,
            request.PageSize,
            cancellationToken
        );

        return new PagedResponse<AdministrativoCobroResponse>
        {
            Items = casos.Select(caso => MapearFila(caso, request.IncluirHistoricos, fechaActual)).ToArray(),
            Page = request.Page,
            PageSize = request.PageSize,
            TotalItems = total,
        };
    }

    private static AdministrativoCobroResponse MapearFila(
        Caso caso,
        bool incluirHistoricos,
        DateOnly fechaActual
    )
    {
        var vigentes = caso.EnviosCobro.Where(x => x.Vigente).ToArray();
        var abiertos = vigentes.Where(EnvioCobroMapper.TieneSeguimientoAbierto).ToArray();
        var visibles = incluirHistoricos ? caso.EnviosCobro.ToArray() : vigentes;

        var clientes = caso.Clientes
            .OrderByDescending(x => x.EsPrincipal)
            .ThenBy(x => x.Cliente.Apellido)
            .ThenBy(x => x.Cliente.Nombre)
            .ThenBy(x => x.ClienteId)
            .Select(x => new ClienteExpedienteCobroResponse
            {
                ClienteId = x.ClienteId,
                Nombre = x.Cliente.Nombre,
                Apellido = x.Cliente.Apellido,
                NombreCompleto = $"{x.Cliente.Apellido}, {x.Cliente.Nombre}",
                Dni = x.Cliente.Dni,
                Cuil = x.Cliente.Cuil,
                Activo = x.Cliente.Activo,
                EsPrincipal = x.EsPrincipal,
                TipoParticipacion = x.TipoParticipacion,
            })
            .ToArray();
        var principales = clientes.Where(x => x.EsPrincipal).ToArray();

        // Vinculados, más los judiciales de envíos propios que ya no están vinculados.
        var vinculados = caso.Expedientes.Select(x => x.Expediente).ToArray();
        var idsVinculados = vinculados.Select(x => x.ExpedienteId).ToHashSet();
        var judiciales = vinculados
            .Concat(caso.EnviosCobro
                .Where(x => !idsVinculados.Contains(x.ExpedienteId))
                .Select(x => x.Expediente))
            .DistinctBy(x => x.ExpedienteId)
            .OrderBy(x => x.ExpedientePadreId.HasValue)
            .ThenBy(x => x.Caratula)
            .ThenBy(x => x.ExpedienteId)
            .Select(expediente => new JudicialCobroResponse
            {
                ExpedienteId = expediente.ExpedienteId,
                TipoExpediente = expediente.TipoExpediente,
                NumeroExpediente = expediente.NumeroExpediente,
                Caratula = expediente.Caratula,
                JuzgadoId = expediente.JuzgadoId,
                JuzgadoNombre = expediente.Juzgado?.Nombre,
                EstadoLegal = expediente.EstadoLegal,
                Activo = expediente.Activo,
                Vinculado = idsVinculados.Contains(expediente.ExpedienteId),
                OtrosCasos = expediente.Casos
                    .Where(x => x.CasoId != caso.CasoId)
                    .OrderBy(x => x.CasoId)
                    .Select(x => new CasoRelacionadoCobroResponse
                    {
                        CasoId = x.CasoId,
                        Titulo = x.Caso.Titulo,
                        TipoExpedienteAdministrativoNombre = x.Caso.TipoExpedienteAdministrativo?.Nombre,
                        EsSentenciaJudicial = EsSentencia(x.Caso),
                        Activo = x.Caso.Activo,
                    })
                    .ToArray(),
                Envios = EnvioCobroMapper.Ordenar(visibles.Where(x => x.ExpedienteId == expediente.ExpedienteId))
                    .Select(x => EnvioCobroMapper.Mapear(x, fechaActual))
                    .ToArray(),
            })
            .ToArray();

        return new AdministrativoCobroResponse
        {
            CasoId = caso.CasoId,
            Titulo = caso.Titulo,
            NumeroExpedienteAnses = caso.NumeroExpedienteAnses,
            NumeroBeneficio = caso.NumeroBeneficio,
            TipoExpedienteAdministrativoId = caso.TipoExpedienteAdministrativoId,
            TipoExpedienteAdministrativoNombre = caso.TipoExpedienteAdministrativo?.Nombre,
            EsSentenciaJudicial = EsSentencia(caso),
            Activo = caso.Activo,
            Clientes = clientes,
            ClientePrincipalId = principales.Length == 1 ? principales[0].ClienteId : null,
            Judiciales = judiciales,
            ProximoVencimiento = abiertos.Length == 0
                ? null
                : abiertos.Min(x => CriteriosAgenda.FechaDeRegla(x.AgendaGeneracionRegla.EntradaAgenda)),
            TieneVencidos = abiertos.Any(x => EnvioCobroMapper.EstaVencido(x, fechaActual)),
            CantidadEnviosVigentes = vigentes.Length,
        };
    }

    private static bool MismosDatos(
        EnvioCobroExpediente envio,
        RegistrarEnvioCobroAdministrativoRequest request
    ) =>
        envio.ExpedienteId == request.ExpedienteId
        && envio.TipoDocumento == request.TipoDocumento
        && envio.FechaEnvio == request.FechaEnvio
        && envio.PlazoCantidad == request.PlazoCantidad
        && envio.PlazoTipoDias == request.TipoDias;

    private static bool EsSentencia(Caso caso) =>
        caso.TipoExpedienteAdministrativo?.Codigo == TipoExpedienteAdministrativo.CodigoSentenciaJudicial;

    private static string Documento(TipoDocumentoCobro tipo) =>
        tipo == TipoDocumentoCobro.Cedula ? "de la cédula" : "del oficio";

    private static string? Coincidente(IEnumerable<string?> valores)
    {
        var distintos = valores.Select(x => string.IsNullOrWhiteSpace(x) ? null : x.Trim()).Distinct().ToArray();
        return distintos.Length == 1 ? distintos[0] : null;
    }
}

// 409 Cobro.AdministrativoCobroExistente, con el administrativo que ya existe.
public sealed record AdministrativoCobroExistenteError(long CasoId)
    : Error(CobroErrors.AdministrativoCobroExistente.Code, CobroErrors.AdministrativoCobroExistente.Message);
