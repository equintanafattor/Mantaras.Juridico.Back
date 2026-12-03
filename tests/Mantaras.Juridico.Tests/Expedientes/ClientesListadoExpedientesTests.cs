using System.Data.Common;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Mantaras.Juridico.Tests.Expedientes;

// GET /api/expedientes (selector "Vincular judicial existente"): clientes y cliente principal
// con el mismo criterio que el listado de cobro, en la misma consulta paginada.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class ClientesListadoExpedientesTests : IAsyncLifetime
{
    private readonly BaseAislada _base;
    private readonly string _marca = "SELECTOR " + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    private readonly Dictionary<string, long> _expedientes = new();
    private readonly Dictionary<string, long> _clientes = new();

    public ClientesListadoExpedientesTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

    public async Task InitializeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        var ahora = DateTime.UtcNow;
        Cliente NuevoCliente(string apellido, bool activo = true) => new()
        {
            Nombre = "Prueba", Apellido = $"{_marca} {apellido}", FechaCreacion = ahora, Activo = activo,
        };

        var (cA, cB, cC, cD) = (NuevoCliente("A"), NuevoCliente("B"), NuevoCliente("C", activo: false), NuevoCliente("D"));

        Caso NuevoCaso(string clave, params (Cliente Cliente, bool Principal)[] clientes)
        {
            var caso = new Caso { Titulo = $"{_marca} caso {clave}", FaseInterna = "PRUEBA", FechaCreacion = ahora, Activo = true };

            foreach (var (cliente, principal) in clientes)
            {
                caso.Clientes.Add(new CasoCliente
                {
                    Caso = caso, Cliente = cliente, EsPrincipal = principal,
                    TipoParticipacion = principal ? TipoParticipacionCliente.Titular : TipoParticipacionCliente.Otro,
                });
            }

            return caso;
        }

        var casos = new Dictionary<string, Caso>
        {
            ["A+B"] = NuevoCaso("A+B", (cA, true), (cB, false)),
            ["C"] = NuevoCaso("C", (cC, true)),
            ["A"] = NuevoCaso("A", (cA, true)),
            ["vacio"] = NuevoCaso("vacio"),
            ["D sin marca"] = NuevoCaso("D sin marca", (cD, false)),
        };

        var definiciones = new (string Clave, string[] Casos)[]
        {
            ("principal y secundario", new[] { "A+B" }),
            ("dos titulares distintos", new[] { "A+B", "C" }),
            ("mismo principal en dos casos", new[] { "A+B", "A" }),
            ("caso sin clientes", new[] { "vacio" }),
            ("unico cliente sin marca", new[] { "D sin marca" }),
        };

        await using var db = _base.CrearContexto();
        db.AddRange(cA, cB, cC, cD);
        db.AddRange(casos.Values);
        var expedientes = new Dictionary<string, Expediente>();

        foreach (var (clave, clavesCasos) in definiciones)
        {
            var expediente = new Expediente
            {
                Caratula = $"{_marca} {clave}", TipoExpediente = TipoExpediente.Incidente, Activo = true,
                FechaCreacion = ahora, UsuarioCreacion = "test",
            };

            foreach (var claveCaso in clavesCasos)
            {
                expediente.Casos.Add(new CasoExpediente { Caso = casos[claveCaso], Expediente = expediente });
            }

            expedientes[clave] = expediente;
            db.Expedientes.Add(expediente);
        }

        await db.SaveChangesAsync();

        foreach (var (clave, expediente) in expedientes)
        {
            _expedientes[clave] = expediente.ExpedienteId;
        }

        (_clientes["A"], _clientes["B"], _clientes["C"], _clientes["D"]) = (cA.ClienteId, cB.ClienteId, cC.ClienteId, cD.ClienteId);
    }

    public async Task DisposeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await using var db = _base.CrearContexto();
        var expedientes = _expedientes.Values.ToArray();
        var clientes = _clientes.Values.ToArray();
        var casos = await db.Casos.Where(x => x.Titulo.StartsWith(_marca)).Select(x => x.CasoId).ToArrayAsync();
        await db.CasosExpedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.Expedientes.Where(x => expedientes.Contains(x.ExpedienteId)).ExecuteDeleteAsync();
        await db.CasosClientes.Where(x => casos.Contains(x.CasoId)).ExecuteDeleteAsync();
        await db.Casos.Where(x => casos.Contains(x.CasoId)).ExecuteDeleteAsync();
        await db.Clientes.Where(x => clientes.Contains(x.ClienteId)).ExecuteDeleteAsync();
    }

    [FactConBase]
    public async Task Informa_clientes_y_principal_con_el_criterio_de_cobro()
    {
        var (items, _) = await ListarAsync();

        var principalYSecundario = Item(items, "principal y secundario");
        Assert.Equal(_clientes["A"], principalYSecundario.ClientePrincipalId);
        Assert.Equal(new[] { _clientes["A"], _clientes["B"] }, principalYSecundario.Clientes.Select(x => x.ClienteId));
        Assert.Equal($"{_marca} A, Prueba", principalYSecundario.Clientes.First().NombreCompleto);

        // Dos titulares distintos: no se elige uno; se devuelven ambos marcados.
        var ambiguo = Item(items, "dos titulares distintos");
        Assert.Null(ambiguo.ClientePrincipalId);
        Assert.Equal(3, ambiguo.Clientes.Count);
        Assert.Equal(2, ambiguo.Clientes.Count(x => x.EsPrincipal));
        Assert.False(ambiguo.Clientes.Single(x => x.ClienteId == _clientes["C"]).Activo);

        // El mismo cliente en dos administrativos cuenta una vez.
        var repetido = Item(items, "mismo principal en dos casos");
        Assert.Equal(_clientes["A"], repetido.ClientePrincipalId);
        Assert.Equal(2, repetido.Clientes.Count);

        var sinClientes = Item(items, "caso sin clientes");
        Assert.Empty(sinClientes.Clientes);
        Assert.Null(sinClientes.ClientePrincipalId);

        Assert.Equal(_clientes["D"], Item(items, "unico cliente sin marca").ClientePrincipalId);
    }

    [FactConBase]
    public async Task Los_clientes_se_cargan_en_la_misma_consulta_del_listado()
    {
        var (items, consultas) = await ListarAsync();

        Assert.Equal(5, items.Count);
        // Una consulta para la página (con clientes) y otra para el total.
        Assert.Equal(2, consultas);
    }

    [FactConBase]
    public async Task Pagina_sin_repetir_judiciales_aunque_tengan_varios_clientes()
    {
        var vistos = new List<long>();

        for (var pagina = 1; pagina <= 3; pagina++)
        {
            var (items, _) = await ListarAsync(pagina, 2);
            vistos.AddRange(items.Select(x => x.ExpedienteId));
        }

        Assert.Equal(_expedientes.Values.Order(), vistos.Order());
    }

    private static ExpedienteListadoResponse Item(IReadOnlyCollection<ExpedienteListadoResponse> items, string clave) =>
        items.Single(x => x.Caratula.EndsWith(" " + clave));

    private async Task<(IReadOnlyCollection<ExpedienteListadoResponse> Items, int Consultas)> ListarAsync(int page = 1, int pageSize = 20)
    {
        var contador = new ContadorConsultas();
        await using var db = new JuridicoDbContext(
            new DbContextOptionsBuilder<JuridicoDbContext>()
                .UseNpgsql(BaseAislada.CadenaConexion!)
                .AddInterceptors(contador)
                .Options
        );
        var usuario = new UsuarioFalso();
        var servicio = new ExpedientesService(
            new ExpedienteRepository(db), new CasoRepository(db), new JuzgadoRepository(db),
            new ReglasVencimientoService(new AgendaRepository(db), usuario), usuario
        );

        var pagina = await servicio.BuscarAsync(new BuscarExpedientesRequest
        {
            Busqueda = _marca, Page = page, PageSize = pageSize,
        });

        Assert.Equal(5, pagina.TotalItems);
        return (pagina.Items, contador.Cantidad);
    }

    private sealed class ContadorConsultas : DbCommandInterceptor
    {
        public int Cantidad { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Cantidad++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "selector";
    }
}
