using System.IO.Compression;
using System.Xml.Linq;
using Mantaras.Juridico.Api.Exportaciones;

namespace Mantaras.Juridico.Tests.Exportaciones;

public sealed class LibroExcelTests
{
    private static readonly XNamespace Hoja = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    [InlineData(51, "AZ")]
    [InlineData(52, "BA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    [InlineData(16_383, "XFD")]
    public void Columna_UsaLetrasDeExcel(int indice, string esperada) =>
        Assert.Equal(esperada, LibroExcel.Columna(indice));

    [Theory]
    [InlineData(-1)]
    [InlineData(16_384)]
    public void Columna_FueraDelRangoDeExcel_Falla(int indice) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LibroExcel.Columna(indice));

    [Fact]
    public void Crear_ConMasDe26Columnas_EscribeReferenciasYAutofiltroValidos()
    {
        const int cantidad = 30;
        var encabezados = Enumerable.Range(1, cantidad).Select(i => $"Col {i}").ToArray();
        var filas = new[] { 1, 2 };

        using var archivo = LibroExcel.Crear("Prueba", encabezados, filas,
            fila => Enumerable.Range(1, cantidad).Select(i => (object?)$"F{fila}C{i}").ToArray(),
            CancellationToken.None);

        GuardarSiSePide(archivo, "columnas-30.xlsx");
        var hoja = LeerHoja(archivo);

        var celdas = hoja.Descendants(Hoja + "c")
            .ToDictionary(c => (string)c.Attribute("r")!, c => c.Value);
        Assert.Equal(cantidad * 3, celdas.Count);
        Assert.Equal("Col 26", celdas["Z1"]);
        Assert.Equal("Col 27", celdas["AA1"]);
        Assert.Equal("Col 30", celdas["AD1"]);
        Assert.Equal("F1C27", celdas["AA2"]);
        Assert.Equal("F2C30", celdas["AD3"]);
        Assert.DoesNotContain(celdas.Keys, r => r.Any(ch => ch is < 'A' or > 'Z' && !char.IsDigit(ch)));

        Assert.Equal("A1:AD3", (string)hoja.Descendants(Hoja + "autoFilter").Single().Attribute("ref")!);
        Assert.Equal(cantidad, hoja.Descendants(Hoja + "col").Count());
    }

    [Fact]
    public void Crear_ConPocasColumnas_NoCambiaLasReferencias()
    {
        using var archivo = LibroExcel.Crear("Prueba", ["A", "B", "C"], new[] { 1 },
            _ => ["x", "y", "z"], CancellationToken.None);

        var hoja = LeerHoja(archivo);

        Assert.Equal(["A1", "B1", "C1", "A2", "B2", "C2"],
            hoja.Descendants(Hoja + "c").Select(c => (string)c.Attribute("r")!));
        Assert.Equal("A1:C2", (string)hoja.Descendants(Hoja + "autoFilter").Single().Attribute("ref")!);
    }

    private static XDocument LeerHoja(Stream archivo)
    {
        archivo.Position = 0;
        using var zip = new ZipArchive(archivo, ZipArchiveMode.Read, leaveOpen: true);
        using var contenido = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(contenido);
    }

    // Con MANTARAS_XLSX_SALIDA, deja el libro en esa carpeta para abrirlo con otra herramienta.
    private static void GuardarSiSePide(Stream archivo, string nombre)
    {
        var carpeta = Environment.GetEnvironmentVariable("MANTARAS_XLSX_SALIDA");
        if (string.IsNullOrWhiteSpace(carpeta)) return;

        Directory.CreateDirectory(carpeta);
        archivo.Position = 0;
        using var destino = File.Create(Path.Combine(carpeta, nombre));
        archivo.CopyTo(destino);
    }
}
