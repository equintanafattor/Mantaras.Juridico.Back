using FluentValidation;
using Mantaras.Juridico.Application.Common.Interfaces;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Agenda.Requests;
using Mantaras.Juridico.Application.Features.Agenda.Responses;
using Mantaras.Juridico.Application.Features.Agenda.Services;
using Mantaras.Juridico.Application.Features.Agenda.Validators;
using Mantaras.Juridico.Application.Features.Catalogos.Requests;
using Mantaras.Juridico.Application.Features.TiposEntradaAgenda.Requests;
using Mantaras.Juridico.Application.Features.TiposEntradaAgenda.Services;
using Mantaras.Juridico.Application.Features.TiposEntradaAgenda.Validators;
using Mantaras.Juridico.Domain.Entities;
using Mantaras.Juridico.Domain.Enums;
using Mantaras.Juridico.Infrastructure.Persistence;
using Mantaras.Juridico.Infrastructure.Persistence.Repositories;
using Mantaras.Juridico.Tests.DiasInhabiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Mantaras.Juridico.Tests.Agenda;

// Entradas sin fecha, idempotencia del alta y clase, con servicios y repositorios reales.
// Cada test corre en una transacción que se revierte, salvo el de concurrencia, que
// necesita confirmar y borra lo que creó.
[Collection(ColeccionBaseAislada.Nombre)]
public sealed class CargaSimpleAgendaTests : IAsyncLifetime
{
    private static readonly AgendaOptions Opciones = new() { PermitirSinFecha = true };

    private readonly BaseAislada _base;
    private readonly string _marca = "CARGA " + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    private JuridicoDbContext _db = null!;
    private IDbContextTransaction _tx = null!;
    private AgendaService _agenda = null!;
    private RecordatoriosAgendaService _recordatorios = null!;
    private ReglasVencimientoService _reglas = null!;
    private TipoEntradaAgenda _categoria = null!;

    public CargaSimpleAgendaTests(BaseAislada baseAislada)
    {
        _base = baseAislada;
    }

    public async Task InitializeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        _db = _base.CrearContexto();
        _tx = await _db.Database.BeginTransactionAsync();

        var usuario = new UsuarioFalso();
        var agendaRepo = new AgendaRepository(_db);
        _agenda = new AgendaService(agendaRepo, usuario, Opciones);
        _recordatorios = new RecordatoriosAgendaService(agendaRepo, new RecordatoriosAgendaRepository(_db), usuario);
        _reglas = new ReglasVencimientoService(agendaRepo, usuario);

        _categoria = CrearCategoria();
        _db.Add(_categoria);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    public async Task DisposeAsync()
    {
        if (BaseAislada.CadenaConexion is null)
        {
            return;
        }

        await _tx.RollbackAsync();
        await _tx.DisposeAsync();
        await _db.DisposeAsync();
    }

    private static DateOnly Hoy => CriteriosAgenda.Hoy();

    private TipoEntradaAgenda CrearCategoria()
    {
        var categoria = new TipoEntradaAgenda
        {
            Nombre = $"{_marca} CATEGORIA", FechaCreacion = DateTime.UtcNow, UsuarioCreacion = "test", Activo = true,
        };

        foreach (var baseCalculo in new[] { BaseCalculoRecordatorioAgenda.Inicio, BaseCalculoRecordatorioAgenda.Vencimiento })
        {
            categoria.RecordatoriosPredeterminados.Add(new RecordatorioPredeterminadoTipoAgenda
            {
                BaseCalculo = baseCalculo, MinutosAnticipacion = 60,
                FechaCreacion = DateTime.UtcNow, UsuarioCreacion = "test", Activo = true,
            });
        }

        return categoria;
    }

    private GuardarEntradaAgendaRequest Pedido(DateOnly? fecha, string titulo = "entrada", string? clave = null) => new()
    {
        TipoEntradaAgendaId = _categoria.TipoEntradaAgendaId,
        Titulo = $"{_marca} {titulo}",
        FechaInicio = fecha,
        ClaveIdempotencia = clave,
    };

    private async Task<EntradaAgendaResponse> CrearAsync(GuardarEntradaAgendaRequest pedido)
    {
        _db.ChangeTracker.Clear();
        var result = await _agenda.CrearAsync(pedido);
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return result.Value!;
    }

    private async Task<EntradaAgendaResponse> ActualizarAsync(long id, GuardarEntradaAgendaRequest pedido)
    {
        _db.ChangeTracker.Clear();
        var result = await _agenda.ActualizarAsync(id, pedido);
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
        return result.Value!;
    }

    private async Task<RecordatorioAgendaResponse[]> AvisosAsync(long entradaAgendaId)
    {
        _db.ChangeTracker.Clear();
        var pagina = await _recordatorios.BuscarAsync(new BuscarRecordatoriosAgendaRequest
        {
            EntradaAgendaId = entradaAgendaId, PageSize = 100,
        });
        return pagina.Items.ToArray();
    }

    private async Task<string[]> ListarAsync(Action<BuscarAgendaRequest>? ajustar = null)
    {
        var filtro = new BuscarAgendaRequest { Busqueda = _marca, PageSize = 100 };
        ajustar?.Invoke(filtro);
        var pagina = await _agenda.BuscarAsync(filtro);
        Assert.Equal(pagina.Items.Count, pagina.TotalItems);
        return pagina.Items.Select(x => x.Titulo[(_marca.Length + 1)..]).ToArray();
    }

    // ---------- Validación (no usa la base) ----------

    private static string[] Validar(bool permitir, Action<GuardarEntradaAgendaRequest> ajustar)
    {
        var pedido = new GuardarEntradaAgendaRequest { TipoEntradaAgendaId = 1, Titulo = "x" };
        ajustar(pedido);
        return new GuardarEntradaAgendaRequestValidator(new AgendaOptions { PermitirSinFecha = permitir })
            .Validate(pedido).Errors.Select(x => x.PropertyName).Distinct().ToArray();
    }

    [Fact]
    public void Sin_fecha_solo_es_valido_con_la_opcion_prendida()
    {
        Assert.Equal(new[] { "FechaInicio" }, Validar(false, _ => { }));
        Assert.Empty(Validar(true, _ => { }));
        Assert.Equal(new[] { "FechaInicio" }, Validar(true, x => x.FechaInicio = default(DateOnly)));
        Assert.Empty(Validar(false, x => x.FechaInicio = Hoy));
    }

    [Fact]
    public void Sin_fecha_no_admite_horas_fin_vencimiento_ni_repeticion()
    {
        Assert.Contains("FechaInicio", Validar(true, x => x.HoraInicio = new TimeOnly(10, 0)));
        Assert.Contains("FechaInicio", Validar(true, x => x.FechaFin = Hoy));
        Assert.Contains("FechaInicio", Validar(true, x => x.HoraFin = new TimeOnly(10, 0)));
        Assert.Contains("FechaInicio", Validar(true, x => x.FechaVencimiento = Hoy));
        Assert.Contains("FechaInicio", Validar(true, x => x.HoraVencimiento = new TimeOnly(10, 0)));
        Assert.Contains("FechaInicio", Validar(true, x => x.Recurrencia = new RecurrenciaEntradaRequest
        {
            Frecuencia = FrecuenciaRecurrenciaAgenda.Diaria, Intervalo = 1, CantidadOcurrencias = 2,
        }));
    }

    [Fact]
    public void Valida_fechas_clave_y_clase()
    {
        Assert.Equal(new[] { "FechaFin" }, Validar(false, x => { x.FechaInicio = Hoy; x.FechaFin = Hoy.AddDays(-1); }));
        Assert.Equal(new[] { "FechaVencimiento" }, Validar(false, x => { x.FechaInicio = Hoy; x.FechaVencimiento = Hoy.AddDays(-1); }));
        Assert.Equal(new[] { "ClaveIdempotencia" }, Validar(false, x => { x.FechaInicio = Hoy; x.ClaveIdempotencia = " "; }));
        Assert.Equal(new[] { "ClaveIdempotencia" }, Validar(false, x => { x.FechaInicio = Hoy; x.ClaveIdempotencia = new string('a', 151); }));
        Assert.Equal(new[] { "Clase" }, Validar(false, x => { x.FechaInicio = Hoy; x.Clase = (ClaseEntradaAgenda)9; }));
    }

    // ---------- Sin fecha ----------

    [FactConBase]
    public async Task Sin_fecha_no_tiene_avisos_ni_esta_atrasada_o_vencida()
    {
        var entrada = await CrearAsync(Pedido(null));

        Assert.Null(entrada.FechaInicio);
        Assert.False(entrada.EstaAtrasada);
        Assert.False(entrada.EstaVencida);
        Assert.False(entrada.ProximaAVencer);
        Assert.Empty(await AvisosAsync(entrada.EntradaAgendaId));

        var manual = await _recordatorios.CrearAsync(entrada.EntradaAgendaId, new CrearRecordatorioAgendaRequest
        {
            BaseCalculo = BaseCalculoRecordatorioAgenda.Inicio, MinutosAnticipacion = 15,
        });
        Assert.Equal(AgendaErrors.FechaBaseRecordatorioNoDisponible.Code, Assert.Single(manual.Errors).Code);
    }

    [FactConBase]
    public async Task Vencimiento_manual_sigue_exigiendo_su_fecha()
    {
        var result = await _agenda.CrearVencimientoManualAsync(Pedido(null));

        Assert.Equal(AgendaErrors.FechaVencimientoObligatoria.Code, Assert.Single(result.Errors).Code);
    }

    [FactConBase]
    public async Task Asignar_fecha_crea_los_avisos_de_la_categoria_y_quitarla_los_da_de_baja()
    {
        var id = (await CrearAsync(Pedido(null))).EntradaAgendaId;
        var fecha = Hoy.AddDays(20);

        var conVencimiento = Pedido(fecha);
        conVencimiento.FechaVencimiento = fecha.AddDays(5);
        await ActualizarAsync(id, conVencimiento);

        var avisos = await AvisosAsync(id);
        Assert.Equal(2, avisos.Length);
        Assert.All(avisos, x => Assert.Equal(OrigenRecordatorioAgenda.Categoria, x.Origen));
        // 9:00 de Argentina (12:00 UTC) menos 60 minutos.
        Assert.Contains(avisos, x => x.FechaProgramadaUtc == fecha.ToDateTime(new TimeOnly(11, 0), DateTimeKind.Utc));

        // Mover la fecha es una edición común: no toca los avisos.
        conVencimiento.FechaInicio = fecha.AddDays(1);
        await ActualizarAsync(id, conVencimiento);
        Assert.Equal(
            avisos.Select(x => (x.RecordatorioAgendaId, x.FechaProgramadaUtc)).Order(),
            (await AvisosAsync(id)).Select(x => (x.RecordatorioAgendaId, x.FechaProgramadaUtc)).Order()
        );

        var manual = await _recordatorios.CrearAsync(id, new CrearRecordatorioAgendaRequest
        {
            BaseCalculo = BaseCalculoRecordatorioAgenda.Inicio, MinutosAnticipacion = 15,
        });
        Assert.True(manual.IsSuccess);
        _db.ChangeTracker.Clear();
        Assert.True((await _recordatorios.AtenderAsync(avisos[0].RecordatorioAgendaId)).IsSuccess);

        await ActualizarAsync(id, Pedido(null));

        // Solo queda el atendido, como historial.
        var restante = Assert.Single(await AvisosAsync(id));
        Assert.Equal(avisos[0].RecordatorioAgendaId, restante.RecordatorioAgendaId);
        Assert.Equal(3, await _db.RecordatoriosAgenda.CountAsync(x => x.EntradaAgendaId == id));

        // Al volver a asignar una fecha se crean de nuevo los de la categoría.
        await ActualizarAsync(id, Pedido(Hoy.AddDays(40)));
        Assert.Equal(2, (await AvisosAsync(id)).Length);
    }

    [FactConBase]
    public async Task Una_ocurrencia_o_una_entrada_de_regla_no_pueden_quedar_sin_fecha()
    {
        var serie = Pedido(Hoy);
        serie.Recurrencia = new RecurrenciaEntradaRequest
        {
            Frecuencia = FrecuenciaRecurrenciaAgenda.Diaria, Intervalo = 1, CantidadOcurrencias = 2,
        };
        var ocurrencia = await CrearAsync(serie);

        var regla = new ReglaVencimiento
        {
            TipoEntradaAgendaId = _categoria.TipoEntradaAgendaId, Nombre = $"{_marca} REGLA", CantidadDias = 10,
            TipoComputo = TipoComputoPlazo.DiasCorridos, FechaCreacion = DateTime.UtcNow, Activo = true,
        };
        _db.ChangeTracker.Clear();
        _db.Add(regla);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var aplicada = await _reglas.AplicarAsync(regla.ReglaVencimientoId, new AplicarReglaVencimientoRequest
        {
            FechaBase = Hoy, OrigenFechaBase = OrigenFechaBaseAgenda.Manual, ClaveIdempotencia = _marca,
        });
        Assert.True(aplicada.IsSuccess);
        Assert.Equal(ClaseEntradaAgenda.Vencimiento, aplicada.Value!.Entrada.Clase);

        foreach (var id in new[] { ocurrencia.EntradaAgendaId, aplicada.Value.Entrada.EntradaAgendaId })
        {
            _db.ChangeTracker.Clear();
            var result = await _agenda.ActualizarAsync(id, Pedido(null));
            Assert.Equal(AgendaErrors.SinFechaNoPermitida.Code, Assert.Single(result.Errors).Code);
        }
    }

    [FactConBase]
    public async Task Listado_ubica_las_sin_fecha_al_final_y_respeta_los_filtros()
    {
        await CrearAsync(Pedido(null, "sin fecha"));
        await CrearAsync(Pedido(Hoy.AddDays(60), "lejana"));
        await CrearAsync(Pedido(Hoy, "hoy"));
        var vence = Pedido(Hoy.AddDays(-5), "vence");
        vence.FechaVencimiento = Hoy.AddDays(3);
        await CrearAsync(vence);

        foreach (var orden in Enum.GetValues<OrdenAgenda>())
        {
            Assert.Equal("sin fecha", (await ListarAsync(x => { x.Orden = orden; x.SoloAbiertas = true; }))[^1]);
        }

        Assert.Equal(4, (await ListarAsync()).Length);
        Assert.Equal(4, (await ListarAsync(x => x.IncluirVencimientos = true)).Length);

        foreach (var vencimientos in new[] { false, true })
        {
            void Hasta(BuscarAgendaRequest x) { x.IncluirVencimientos = vencimientos; x.Hasta = Hoy.AddDays(30); x.Orden = OrdenAgenda.Referencia; }
            void Desde(BuscarAgendaRequest x) { x.IncluirVencimientos = vencimientos; x.Desde = Hoy; }
            void Rango(BuscarAgendaRequest x) { Hasta(x); x.Desde = Hoy; }

            foreach (var filtro in new Action<BuscarAgendaRequest>[] { Hasta, Desde, Rango })
            {
                var sin = await ListarAsync(filtro);
                var con = await ListarAsync(x => { filtro(x); x.IncluirSinFecha = true; });

                Assert.DoesNotContain("sin fecha", sin);
                Assert.Equal(sin.Append("sin fecha"), con);
            }
        }

        // IncluirSinFecha no saltea los demás filtros.
        Assert.Empty(await ListarAsync(x =>
        {
            x.Hasta = Hoy; x.IncluirSinFecha = true; x.Estado = EstadoEntradaAgenda.Completada;
        }));
    }

    [FactConBase]
    public async Task Panel_no_cuenta_las_sin_fecha()
    {
        var panel = new PanelRepository(_db);
        var antes = await panel.ObtenerResumenAgendaAsync(Hoy, 1000);

        var id = (await CrearAsync(Pedido(null))).EntradaAgendaId;
        var despues = await panel.ObtenerResumenAgendaAsync(Hoy, 1000);

        Assert.Equal(
            (antes.Hoy, antes.Proximos, antes.Vencidos, antes.Atrasados, antes.ElementosProximos.Count),
            (despues.Hoy, despues.Proximos, despues.Vencidos, despues.Atrasados, despues.ElementosProximos.Count)
        );
        Assert.DoesNotContain(despues.ElementosProximos, x => x.EntradaAgendaId == id);
    }

    [FactConBase]
    public async Task La_base_rechaza_datos_inconsistentes()
    {
        var id = (await CrearAsync(Pedido(null))).EntradaAgendaId;

        async Task<string?> AplicarAsync(string asignacion)
        {
            await _tx.CreateSavepointAsync("control");
            try
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "UPDATE \"EntradasAgenda\" SET " + asignacion + " WHERE \"EntradaAgendaId\" = {0}", id
                );
                return null;
            }
            catch (PostgresException ex)
            {
                return ex.ConstraintName;
            }
            finally
            {
                await _tx.RollbackToSavepointAsync("control");
            }
        }

        Assert.Equal("CK_EntradasAgenda_SinFecha", await AplicarAsync("\"FechaVencimiento\" = CURRENT_DATE"));
        Assert.Equal("CK_EntradasAgenda_SinFecha", await AplicarAsync("\"HoraInicio\" = '10:00'"));
        Assert.Equal("CK_EntradasAgenda_Clase", await AplicarAsync("\"Clase\" = 9"));
        Assert.Equal("CK_EntradasAgenda_Idempotencia", await AplicarAsync("\"ClaveIdempotencia\" = 'sola'"));
        Assert.Null(await AplicarAsync("\"Clase\" = 1"));
    }

    // ---------- Idempotencia ----------

    [FactConBase]
    public async Task Misma_clave_y_mismos_datos_devuelve_la_entrada_aunque_se_haya_editado()
    {
        var clave = Guid.NewGuid().ToString();
        var creada = await CrearAsync(Pedido(Hoy, clave: clave));
        await ActualizarAsync(creada.EntradaAgendaId, Pedido(Hoy.AddDays(1), "editada"));

        // La categoría dada de baja no impide recuperar la entrada ya creada.
        await _db.TiposEntradaAgenda.Where(x => x.TipoEntradaAgendaId == _categoria.TipoEntradaAgendaId)
            .ExecuteUpdateAsync(x => x.SetProperty(t => t.Activo, false));

        var reintento = Pedido(Hoy, clave: $" {clave} ");
        reintento.Titulo = $"  {reintento.Titulo} ";
        reintento.Descripcion = "  ";
        var repetida = await CrearAsync(reintento);

        Assert.Equal(creada.EntradaAgendaId, repetida.EntradaAgendaId);
        Assert.Equal($"{_marca} editada", repetida.Titulo);
        Assert.Single(await ListarAsync());
    }

    [FactConBase]
    public async Task Misma_clave_con_otros_datos_es_un_error_en_los_dos_endpoints()
    {
        var clave = Guid.NewGuid().ToString();
        var original = Pedido(Hoy, clave: clave);
        original.FechaVencimiento = Hoy.AddDays(5);
        _db.ChangeTracker.Clear();
        var creada = await _agenda.CrearVencimientoManualAsync(original);
        Assert.True(creada.IsSuccess);

        var variantes = new Action<GuardarEntradaAgendaRequest>[]
        {
            x => x.Titulo += " otra",
            x => x.FechaVencimiento = Hoy.AddDays(6),
            x => x.Clase = ClaseEntradaAgenda.Vencimiento,
            x => x.ClienteIds = new long[] { 1 },
            x => x.Recurrencia = new RecurrenciaEntradaRequest
            {
                Frecuencia = FrecuenciaRecurrenciaAgenda.Diaria, Intervalo = 1, CantidadOcurrencias = 2,
            },
        };

        foreach (var variante in variantes)
        {
            var pedido = Pedido(Hoy, clave: clave);
            pedido.FechaVencimiento = Hoy.AddDays(5);
            variante(pedido);

            foreach (var result in new[] { await _agenda.CrearAsync(pedido), await _agenda.CrearVencimientoManualAsync(pedido) })
            {
                Assert.Equal(AgendaErrors.ClaveIdempotenciaConOtrosDatos.Code, Assert.Single(result.Errors).Code);
            }
        }

        Assert.Single(await ListarAsync());
    }

    [FactConBase]
    public async Task Sin_clave_cada_alta_crea_una_entrada()
    {
        var primera = await CrearAsync(Pedido(Hoy));
        var segunda = await CrearAsync(Pedido(Hoy));

        Assert.NotEqual(primera.EntradaAgendaId, segunda.EntradaAgendaId);
    }

    [Fact]
    public void El_orden_de_los_ids_no_cambia_la_huella()
    {
        // HuellaAltaAgenda es interna: se comprueba a través del mismo contrato que usa el servicio.
        var calcular = typeof(AgendaService).Assembly
            .GetType("Mantaras.Juridico.Application.Features.Agenda.Services.HuellaAltaAgenda")!
            .GetMethod("Calcular")!;

        string Huella(params long[] ids) => (string)calcular.Invoke(null, new object[]
        {
            new GuardarEntradaAgendaRequest { Titulo = "x", FechaInicio = new DateOnly(2026, 12, 1), CasoIds = ids },
        })!;

        Assert.Equal(64, Huella(1).Length);
        Assert.Equal(Huella(1, 2, 3), Huella(3, 1, 2));
        Assert.NotEqual(Huella(1, 2), Huella(1, 3));
    }

    [FactConBase]
    public async Task Ocho_altas_simultaneas_con_la_misma_clave_crean_una_sola_serie()
    {
        // Datos confirmados en la base: las conexiones en paralelo no ven la transacción del test.
        var categoria = CrearCategoria();
        categoria.Nombre += " CONCURRENTE";
        await using (var db = _base.CrearContexto())
        {
            db.Add(categoria);
            await db.SaveChangesAsync();
        }

        try
        {
            var clave = Guid.NewGuid().ToString();

            async Task<long> CrearEnParaleloAsync()
            {
                await using var db = _base.CrearContexto();
                var servicio = new AgendaService(new AgendaRepository(db), new UsuarioFalso(), Opciones);
                var result = await servicio.CrearAsync(new GuardarEntradaAgendaRequest
                {
                    TipoEntradaAgendaId = categoria.TipoEntradaAgendaId, Titulo = _marca,
                    FechaInicio = Hoy, ClaveIdempotencia = clave,
                    Recurrencia = new RecurrenciaEntradaRequest
                    {
                        Frecuencia = FrecuenciaRecurrenciaAgenda.Semanal, Intervalo = 1, CantidadOcurrencias = 3,
                    },
                });
                Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code)));
                return result.Value!.EntradaAgendaId;
            }

            var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(CrearEnParaleloAsync)));

            Assert.Single(ids.Distinct());
            await using var control = _base.CrearContexto();
            var creadas = await control.EntradasAgenda
                .Where(x => x.TipoEntradaAgendaId == categoria.TipoEntradaAgendaId)
                .ToListAsync();
            Assert.Equal(3, creadas.Count);
            Assert.Single(creadas.Select(x => x.RecurrenciaAgendaId).Distinct());
            Assert.Equal(ids[0], Assert.Single(creadas, x => x.ClaveIdempotencia == clave).EntradaAgendaId);
        }
        finally
        {
            await using var db = _base.CrearContexto();
            var entradas = db.EntradasAgenda.Where(x => x.TipoEntradaAgendaId == categoria.TipoEntradaAgendaId);
            var series = await entradas.Select(x => x.RecurrenciaAgendaId).Distinct().ToListAsync();
            await db.RecordatoriosAgenda
                .Where(x => x.EntradaAgenda.TipoEntradaAgendaId == categoria.TipoEntradaAgendaId)
                .ExecuteDeleteAsync();
            await entradas.ExecuteDeleteAsync();
            await db.Set<RecurrenciaAgenda>().Where(x => series.Contains(x.RecurrenciaAgendaId)).ExecuteDeleteAsync();
            await db.Set<RecordatorioPredeterminadoTipoAgenda>()
                .Where(x => x.TipoEntradaAgendaId == categoria.TipoEntradaAgendaId)
                .ExecuteDeleteAsync();
            await db.TiposEntradaAgenda
                .Where(x => x.TipoEntradaAgendaId == categoria.TipoEntradaAgendaId)
                .ExecuteDeleteAsync();
        }
    }

    // ---------- Clase ----------

    [FactConBase]
    public async Task La_clase_se_guarda_en_toda_la_serie_y_se_conserva_si_la_edicion_no_la_envia()
    {
        var pedido = Pedido(Hoy);
        pedido.Clase = ClaseEntradaAgenda.Tarea;
        pedido.FechaVencimiento = Hoy.AddDays(2);
        pedido.Recurrencia = new RecurrenciaEntradaRequest
        {
            Frecuencia = FrecuenciaRecurrenciaAgenda.Diaria, Intervalo = 1, CantidadOcurrencias = 3,
        };
        var entrada = await CrearAsync(pedido);

        var listado = await _agenda.BuscarAsync(new BuscarAgendaRequest { Busqueda = _marca, PageSize = 100 });
        Assert.Equal(3, listado.Items.Count);
        Assert.All(listado.Items, x => Assert.Equal(ClaseEntradaAgenda.Tarea, x.Clase));

        Assert.Equal(ClaseEntradaAgenda.Tarea, (await ActualizarAsync(entrada.EntradaAgendaId, Pedido(Hoy))).Clase);

        var comoCita = Pedido(Hoy);
        comoCita.Clase = ClaseEntradaAgenda.Cita;
        Assert.Equal(ClaseEntradaAgenda.Cita, (await ActualizarAsync(entrada.EntradaAgendaId, comoCita)).Clase);

        Assert.Null((await CrearAsync(Pedido(Hoy))).Clase);
    }

    [FactConBase]
    public async Task La_categoria_informa_su_clase_y_la_conserva_al_renombrarla()
    {
        var servicio = new TiposEntradaAgendaService(
            new TipoEntradaAgendaRepository(_db), new UsuarioFalso(),
            new GuardarTipoEntradaAgendaRequestValidator(), new InlineValidator<BuscarCatalogosRequest>()
        );

        var creada = await servicio.CrearAsync(new GuardarTipoEntradaAgendaRequest
        {
            Nombre = $"{_marca} PROPIA", ClasePredeterminada = ClaseEntradaAgenda.Cita,
        });
        Assert.True(creada.IsSuccess);
        var id = creada.Value!.TipoEntradaAgendaId;

        var renombrada = await servicio.ActualizarAsync(id, new GuardarTipoEntradaAgendaRequest { Nombre = $"{_marca} RENOMBRADA" });
        Assert.Equal(ClaseEntradaAgenda.Cita, renombrada.Value!.ClasePredeterminada);

        var cambiada = await servicio.ActualizarAsync(id, new GuardarTipoEntradaAgendaRequest
        {
            Nombre = $"{_marca} RENOMBRADA", ClasePredeterminada = ClaseEntradaAgenda.Tarea,
        });
        Assert.Equal(ClaseEntradaAgenda.Tarea, cambiada.Value!.ClasePredeterminada);

        var opciones = await _agenda.ObtenerOpcionesAsync();
        Assert.True(opciones.PermiteSinFecha);
        Assert.Equal(ClaseEntradaAgenda.Tarea, opciones.TiposEntrada.Single(x => x.Id == id).ClasePredeterminada);
        Assert.Null(opciones.TiposEntrada.Single(x => x.Id == _categoria.TipoEntradaAgendaId).ClasePredeterminada);
    }

    private sealed class UsuarioFalso : ICurrentUserService
    {
        public long? UsuarioId => null;

        public string Usuario => "pruebas-carga-simple";
    }
}
