using Mantaras.Juridico.Api.Exportaciones;
using Mantaras.Juridico.Application.Features.Cobro.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Tests.Exportaciones;

// Excel de Cobro: una fila por envío; los administrativos sin envíos, en una fila sin datos de envío.
public sealed class ExcelCobroTests
{
    private static readonly string[] Predeterminadas =
    {
        "administrativo", "clientes", "clientePrincipal", "caratula", "numeroExpediente", "documento",
        "fechaEnvio", "plazo", "vencimiento", "fechaAgenda", "estadoSeguimiento", "estadoEnvio",
    };

    [Fact]
    public void Columnas_predeterminadas_y_claves_unicas()
    {
        Assert.Null(CatalogosListados.Cobro.Seleccionar(null, out var seleccion));
        Assert.Equal(Predeterminadas, seleccion.Select(x => x.Clave));
        Assert.Equal(
            "Exportacion.ColumnaDesconocida",
            CatalogosListados.Cobro.Seleccionar(new[] { "expedienteId" }, out _)!.Codigo
        );
        Assert.Null(CatalogosListados.Cobro.Seleccionar(new[] { "motivoAnulacion", "administrativo" }, out var dos));
        Assert.Equal(new[] { "administrativo", "motivoAnulacion" }, dos.Select(x => x.Clave));
    }

    [Fact]
    public void Una_fila_por_envio_y_una_por_administrativo_sin_envios()
    {
        var vigente = Envio(1, plazo: new PlazoCobroResponse { Cantidad = 30, TipoDias = TipoDiasPlazoCobro.Corridos, Descripcion = "30 días corridos" });
        var historico = Envio(2, plazo: null, estado: EstadoEnvioCobro.Retirado);
        var conEnvios = Administrativo(10, "Con envíos",
            Judicial(100, "Judicial A", vigente, historico),
            Judicial(101, "Judicial B"));
        var sinEnvios = Administrativo(20, "Sin envíos", Judicial(200, "Judicial C"), Judicial(201, "Judicial D"));
        var suelto = Administrativo(30, "Sin judiciales");

        var filas = CatalogosListados.FilasCobro(new[] { conEnvios, sinEnvios, suelto });

        Assert.Equal(4, filas.Count);
        Assert.Equal(new long?[] { 1, 2, null, null }, filas.Select(x => x.Envio?.EnvioCobroExpedienteId));

        var valores = filas.Select(Valores).ToArray();
        Assert.Equal(("Judicial A", "30 días corridos", "Vigente"), (valores[0]["caratula"], valores[0]["plazo"], valores[0]["estadoEnvio"]));
        Assert.Equal(("Plazo no registrado", "Retirado"), (valores[1]["plazo"], valores[1]["estadoEnvio"]));
        Assert.Equal("Judicial C; Judicial D", valores[2]["caratula"]);
        Assert.Null(valores[2]["plazo"]);
        Assert.Null(valores[2]["documento"]);
        Assert.Null(valores[3]["caratula"]);
        Assert.Equal("Sin judiciales", valores[3]["administrativo"]);
    }

    [Fact]
    public void Todas_las_columnas_generan_el_libro()
    {
        var anulado = Envio(3, plazo: null, estado: EstadoEnvioCobro.Anulado);
        anulado.FechaAnulacion = DateTime.UtcNow;
        anulado.UsuarioAnulacion = "ana";
        anulado.MotivoAnulacion = "motivo";
        anulado.DiasParaSeguimiento = -4;
        var filas = CatalogosListados.FilasCobro(new[]
        {
            Administrativo(1, "Con envíos", Judicial(10, "J", Envio(1, plazo: null), anulado)),
            Administrativo(2, "Sin envíos", Judicial(20, "K")),
            Administrativo(3, "Sin judiciales"),
        });
        var columnas = CatalogosListados.Cobro.Columnas;

        // Cada valor tiene que ser un tipo de celda admitido (texto, fecha, fecha y hora o decimal).
        foreach (var fila in filas)
        {
            Assert.All(columnas, c => Assert.True(
                c.Valor(fila) is null or string or DateOnly or DateTime or decimal,
                $"{c.Clave}: {c.Valor(fila)?.GetType().Name}"
            ));
        }

        using var archivo = LibroExcel.Crear("Cobro", columnas.Select(c => c.Encabezado).ToArray(), filas,
            fila => columnas.Select(c => c.Valor(fila)).ToArray(), CancellationToken.None);
        Assert.True(archivo.Length > 0);
    }

    private static Dictionary<string, object?> Valores(FilaCobro fila) =>
        CatalogosListados.Cobro.Columnas.ToDictionary(x => x.Clave, x => x.Valor(fila));

    private static EnvioCobroResponse Envio(long id, PlazoCobroResponse? plazo, EstadoEnvioCobro estado = EstadoEnvioCobro.Vigente) => new()
    {
        EnvioCobroExpedienteId = id, TipoDocumento = TipoDocumentoCobro.Cedula, FechaEnvio = new DateOnly(2026, 1, 5),
        Plazo = plazo, Estado = estado, FechaVencimiento = new DateOnly(2026, 2, 4), FechaSeguimiento = new DateOnly(2026, 2, 4),
        EstadoSeguimiento = EstadoEntradaAgenda.Pendiente, FechaRegistro = DateTime.UtcNow,
        Retirado = estado == EstadoEnvioCobro.Retirado,
    };

    private static JudicialCobroResponse Judicial(long id, string caratula, params EnvioCobroResponse[] envios) => new()
    {
        ExpedienteId = id, Caratula = caratula, Activo = true, Vinculado = true, Envios = envios,
    };

    private static AdministrativoCobroResponse Administrativo(long id, string titulo, params JudicialCobroResponse[] judiciales) => new()
    {
        CasoId = id, Titulo = titulo, Activo = true, EsSentenciaJudicial = true, Judiciales = judiciales,
    };
}
