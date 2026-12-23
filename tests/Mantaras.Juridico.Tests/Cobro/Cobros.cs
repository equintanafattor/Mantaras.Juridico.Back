using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Common.Results;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Casos.Services;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Services;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;

namespace Mantaras.Juridico.Tests.Cobro;

// Escenarios de cobro por administrativo sobre la base aislada, con los servicios reales.
// Todo lo creado lleva la marca en el título del administrativo o en la carátula del judicial.
internal sealed class Cobros
{
    private readonly BaseAislada _base;

    public Cobros(BaseAislada baseAislada, string prefijo)
    {
        _base = baseAislada;
        Marca = $"{prefijo} {Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
    }

    public string Marca { get; }

    public static DateOnly Hoy => CriteriosAgenda.Hoy();

    public static ExpedientesService Expedientes(JuridicoDbContext db, string usuario)
    {
        var actual = new UsuarioDePrueba(usuario);
        return new ExpedientesService(
            new ExpedienteRepository(db), new CasoRepository(db), new JuzgadoRepository(db),
            new ReglasVencimientoService(new AgendaRepository(db), actual), actual
        );
    }

    public static CobroService Servicio(JuridicoDbContext db, string usuario)
    {
        var actual = new UsuarioDePrueba(usuario);
        return new CobroService(
            new CobroRepository(db),
            new CasosService(
                new CasoRepository(db), new ClienteRepository(db), actual, new TipoBeneficioRepository(db),
                new TipoExpedienteAdministrativoRepository(db), new JuzgadoRepository(db)
            ),
            Expedientes(db, usuario),
            new ReglasVencimientoService(new AgendaRepository(db), actual),
            actual
        );
    }

    public static AgendaService Agenda(JuridicoDbContext db) =>
        new(new AgendaRepository(db), new UsuarioDePrueba("agenda"), new AgendaOptions());

    public JuridicoDbContext Contexto() => _base.CrearContexto();

    public async Task<long> TipoSentenciaIdAsync()
    {
        await using var db = _base.CrearContexto();
        return await db.TiposExpedienteAdministrativo
            .Where(x => x.Codigo == TipoExpedienteAdministrativo.CodigoSentenciaJudicial)
            .Select(x => x.TipoExpedienteAdministrativoId)
            .SingleAsync();
    }

    // Un judicial con su administrativo original (sin tipo) y, si se pide, un administrativo
    // SENTENCIA JUDICIAL vinculado. Los clientes van solo en el original.
    public async Task<Escenario> CrearAsync(string nombre, bool conSentencia = true, int clientes = 1)
    {
        var ahora = DateTime.UtcNow;
        var titulo = $"{Marca} {nombre}";
        var original = new Caso { Titulo = $"{titulo} original", FaseInterna = "PRUEBA", FechaCreacion = ahora, Activo = true };

        for (var i = 0; i < clientes; i++)
        {
            original.Clientes.Add(new CasoCliente
            {
                Caso = original,
                Cliente = new Cliente
                {
                    Nombre = $"Nombre{i}", Apellido = $"{Marca} Cliente{i}", FechaCreacion = ahora, Activo = true,
                },
                TipoParticipacion = i == 0 ? TipoParticipacionCliente.Titular : TipoParticipacionCliente.Heredero,
                EsPrincipal = i == 0,
            });
        }

        var expediente = new Expediente
        {
            Caratula = $"{titulo} judicial", TipoExpediente = TipoExpediente.Principal, Activo = true,
            FechaCreacion = ahora, UsuarioCreacion = "test",
        };
        expediente.Casos.Add(new CasoExpediente { Caso = original, Expediente = expediente });

        Caso? sentencia = null;
        if (conSentencia)
        {
            sentencia = new Caso
            {
                Titulo = $"{titulo} sentencia", FaseInterna = "PRUEBA", FechaCreacion = ahora, Activo = true,
                TipoExpedienteAdministrativoId = await TipoSentenciaIdAsync(),
            };
            expediente.Casos.Add(new CasoExpediente { Caso = sentencia, Expediente = expediente });
        }

        await using (var db = _base.CrearContexto())
        {
            db.Add(expediente);
            await db.SaveChangesAsync();
        }

        return new Escenario(expediente.ExpedienteId, original.CasoId, sentencia?.CasoId ?? 0);
    }

    public async Task<Result<(EnvioCobroResponse Envio, bool Creado)>> RegistrarAsync(
        long casoId,
        long expedienteId,
        DateOnly? fechaEnvio = null,
        int plazo = 120,
        TipoDiasPlazoCobro tipoDias = TipoDiasPlazoCobro.Judiciales,
        string? clave = null,
        TipoDocumentoCobro documento = TipoDocumentoCobro.Cedula,
        string usuario = "editor"
    )
    {
        await using var db = _base.CrearContexto();
        return await Servicio(db, usuario).RegistrarEnvioAsync(casoId, new RegistrarEnvioCobroAdministrativoRequest
        {
            ExpedienteId = expedienteId,
            TipoDocumento = documento,
            FechaEnvio = fechaEnvio ?? Hoy.AddYears(-1),
            PlazoCantidad = plazo,
            TipoDias = tipoDias,
            ClaveSolicitud = clave ?? Guid.NewGuid().ToString(),
        });
    }

    public async Task<EnvioCobroResponse> RegistrarOkAsync(Escenario escenario, DateOnly? fechaEnvio = null, int plazo = 120)
    {
        var result = await RegistrarAsync(escenario.SentenciaId, escenario.ExpedienteId, fechaEnvio, plazo);
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return result.Value.Envio;
    }

    // Deja el envío como uno anterior a cobro por administrativo y retirado con "Quitar de cobro":
    // sin plazo ni clave, retirado y con la entrada cancelada (lo que hacía el retiro).
    public async Task ConvertirEnHistoricoRetiradoAsync(long envioId, string usuario = "historico")
    {
        await using var db = _base.CrearContexto();
        var ahora = DateTime.UtcNow;
        var envio = await db.EnviosCobroExpedientes
            .Include(x => x.AgendaGeneracionRegla).ThenInclude(x => x.EntradaAgenda)
            .SingleAsync(x => x.EnvioCobroExpedienteId == envioId);
        envio.PlazoCantidad = null;
        envio.PlazoTipoDias = null;
        envio.ClaveSolicitud = null;
        envio.FechaRetiro = ahora;
        envio.UsuarioRetiro = usuario;
        envio.AgendaGeneracionRegla.EntradaAgenda.Estado = EstadoEntradaAgenda.Cancelada;
        await db.SaveChangesAsync();
    }

    public async Task LimpiarAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await using var db = _base.CrearContexto();
        var casos = await db.Casos.Where(x => x.Titulo.StartsWith(Marca)).Select(x => x.CasoId).ToArrayAsync();
        var expedientes = await db.Expedientes.Where(x => x.Caratula.StartsWith(Marca)).Select(x => x.ExpedienteId).ToArrayAsync();
        var generaciones = await db.EnviosCobroExpedientes
            .Where(x => casos.Contains(x.CasoId) || expedientes.Contains(x.ExpedienteId))
            .Select(x => x.AgendaGeneracionReglaId)
            .ToArrayAsync();
        var entradas = await db.AgendaGeneracionesReglas
            .Where(x => generaciones.Contains(x.AgendaGeneracionReglaId)
                || (x.ExpedienteOrigenId != null && expedientes.Contains(x.ExpedienteOrigenId.Value)))
            .Select(x => x.EntradaAgendaId)
            .ToArrayAsync();
        var clientes = await db.CasosClientes.Where(x => casos.Contains(x.CasoId)).Select(x => x.ClienteId).ToArrayAsync();

        await db.EnviosCobroExpedientes.Where(x => casos.Contains(x.CasoId) || expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.AgendaGeneracionesReglas.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.RecordatoriosAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.EntradasAgendaCasos.Where(x => entradas.Contains(x.EntradaAgendaId) || casos.Contains(x.CasoId)).ExecuteDeleteAsync();
        await db.EntradasAgendaExpedientes.Where(x => entradas.Contains(x.EntradaAgendaId) || expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.EntradasAgendaClientes.Where(x => entradas.Contains(x.EntradaAgendaId) || clientes.Contains(x.ClienteId)).ExecuteDeleteAsync();
        await db.EntradasAgenda.Where(x => entradas.Contains(x.EntradaAgendaId)).ExecuteDeleteAsync();
        await db.CasosExpedientes.Where(x => casos.Contains(x.CasoId) || expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Expedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.CasosClientes.Where(x => casos.Contains(x.CasoId)).ExecuteDeleteAsync();
        await db.Casos.Where(x => casos.Contains(x.CasoId)).ExecuteDeleteAsync();
        await db.Clientes.Where(x => clientes.Contains(x.ClienteId)).ExecuteDeleteAsync();
    }
}

internal sealed record Escenario(long ExpedienteId, long OriginalId, long SentenciaId);

internal sealed class UsuarioDePrueba : ICurrentUserService
{
    public UsuarioDePrueba(string usuario)
    {
        Usuario = usuario;
    }

    public long? UsuarioId => null;

    public string Usuario { get; }
}
