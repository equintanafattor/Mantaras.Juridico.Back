using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Text.RegularExpressions;

namespace Mantaras.Juridico.Api.Exportaciones;

internal static partial class LibroExcel
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string Hoja = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static Stream Crear<T>(
        string nombre, string[] columnas, IReadOnlyCollection<T> elementos,
        Func<T, object?[]> proyectar, CancellationToken cancellationToken)
    {
        var salida = new MemoryStream();
        try
        {
            using (var zip = new ZipArchive(salida, ZipArchiveMode.Create, leaveOpen: true))
            {
                Escribir(zip, "[Content_Types].xml", """
                    <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                      <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                      <Default Extension="xml" ContentType="application/xml"/>
                      <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                      <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                      <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                    </Types>
                    """);
                Escribir(zip, "_rels/.rels", """
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                    </Relationships>
                    """);
                Escribir(zip, "xl/workbook.xml", $"""
                    <workbook xmlns="{Hoja}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                      <sheets><sheet name="{nombre}" sheetId="1" r:id="rId1"/></sheets>
                    </workbook>
                    """);
                Escribir(zip, "xl/_rels/workbook.xml.rels", """
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                      <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                    </Relationships>
                    """);
                Escribir(zip, "xl/styles.xml", $"""
                    <styleSheet xmlns="{Hoja}">
                      <numFmts count="2"><numFmt numFmtId="164" formatCode="dd/mm/yyyy"/><numFmt numFmtId="165" formatCode="dd/mm/yyyy hh:mm"/></numFmts>
                      <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>
                      <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
                      <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                      <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                      <cellXfs count="4">
                        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                        <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
                        <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                        <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                      </cellXfs>
                      <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                    </styleSheet>
                    """);

                using var hoja = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
                using var xml = XmlWriter.Create(hoja);
                xml.WriteStartElement("worksheet", Hoja);
                xml.WriteStartElement("sheetViews", Hoja);
                xml.WriteStartElement("sheetView", Hoja);
                xml.WriteAttributeString("workbookViewId", "0");
                xml.WriteStartElement("pane", Hoja);
                xml.WriteAttributeString("ySplit", "1");
                xml.WriteAttributeString("topLeftCell", "A2");
                xml.WriteAttributeString("activePane", "bottomLeft");
                xml.WriteAttributeString("state", "frozen");
                xml.WriteEndElement();
                xml.WriteEndElement();
                xml.WriteEndElement();

                xml.WriteStartElement("cols", Hoja);
                for (var i = 0; i < columnas.Length; i++)
                {
                    xml.WriteStartElement("col", Hoja);
                    xml.WriteAttributeString("min", Numero(i + 1));
                    xml.WriteAttributeString("max", Numero(i + 1));
                    xml.WriteAttributeString("width", Numero(Math.Max(18, columnas[i].Length + 5)));
                    xml.WriteAttributeString("customWidth", "1");
                    xml.WriteEndElement();
                }
                xml.WriteEndElement();

                xml.WriteStartElement("sheetData", Hoja);
                EscribirFila(xml, 1, columnas);
                var fila = 1;
                foreach (var elemento in elementos)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EscribirFila(xml, ++fila, proyectar(elemento));
                }
                xml.WriteEndElement();
                xml.WriteStartElement("autoFilter", Hoja);
                xml.WriteAttributeString("ref", $"A1:{Columna(columnas.Length - 1)}{Numero(fila)}");
                xml.WriteEndElement();
                xml.WriteEndElement();
            }
            salida.Position = 0;
            return salida;
        }
        catch
        {
            salida.Dispose();
            throw;
        }
    }

    private static void Escribir(ZipArchive zip, string ruta, string xml)
    {
        using var escritor = new StreamWriter(zip.CreateEntry(ruta).Open());
        escritor.Write(xml);
    }

    private static void EscribirFila(XmlWriter xml, int fila, object?[] valores)
    {
        xml.WriteStartElement("row", Hoja);
        xml.WriteAttributeString("r", Numero(fila));
        for (var i = 0; i < valores.Length; i++)
        {
            if (valores[i] is not { } valor) continue;

            xml.WriteStartElement("c", Hoja);
            xml.WriteAttributeString("r", $"{Columna(i)}{Numero(fila)}");
            switch (valor)
            {
                case string texto:
                    if (texto.Length > 32_767) throw new CeldaExcelDemasiadoLargaException();

                    xml.WriteAttributeString("t", "inlineStr");
                    if (fila == 1) xml.WriteAttributeString("s", "1");
                    xml.WriteStartElement("is", Hoja);
                    xml.WriteStartElement("t", Hoja);
                    xml.WriteAttributeString("xml", "space", null, "preserve");
                    xml.WriteString(EscaparTexto(texto));
                    xml.WriteEndElement();
                    xml.WriteEndElement();
                    break;
                case DateOnly fecha:
                    EscribirFecha(xml, fecha.ToDateTime(TimeOnly.MinValue), "2");
                    break;
                case DateTime fecha:
                    EscribirFecha(xml, fecha, "3");
                    break;
                case decimal monto:
                    xml.WriteElementString("v", Hoja, monto.ToString(CultureInfo.InvariantCulture));
                    break;
                default:
                    throw new InvalidOperationException("Tipo de celda Excel no admitido.");
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    private static void EscribirFecha(XmlWriter xml, DateTime fecha, string estilo)
    {
        // Excel reserva el serial 60 para un 29/02/1900 inexistente.
        var serial = (fecha - new DateTime(1899, 12, 31)).TotalDays;
        if (fecha >= new DateTime(1900, 3, 1)) serial++;
        xml.WriteAttributeString("s", estilo);
        xml.WriteElementString("v", Hoja, serial.ToString(CultureInfo.InvariantCulture));
    }

    private static string EscaparTexto(string texto) =>
        CaracteresEspeciales().Replace(texto, coincidencia => coincidencia.Length == 1
            ? $"_x{(int)coincidencia.Value[0]:X4}_"
            : "_x005F_" + coincidencia.Value[1..]);

    [GeneratedRegex(@"_x[0-9A-Fa-f]{4}_|[\x00-\x08\x0B\x0C\x0D\x0E-\x1F\uFFFE\uFFFF]")]
    private static partial Regex CaracteresEspeciales();

    private static string Numero(int numero) => numero.ToString(CultureInfo.InvariantCulture);

    // Excel admite hasta 16384 columnas (A … XFD).
    public const int MaxColumnas = 16_384;

    // Letra de columna de Excel para un índice desde 0: 0 → A, 25 → Z, 26 → AA, 701 → ZZ, 702 → AAA.
    internal static string Columna(int indice)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(indice);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(indice, MaxColumnas);

        Span<char> letras = stackalloc char[3];
        var inicio = letras.Length;
        for (var numero = indice + 1; numero > 0; numero = (numero - 1) / 26)
        {
            letras[--inicio] = (char)('A' + (numero - 1) % 26);
        }

        return new string(letras[inicio..]);
    }
}

internal sealed class CeldaExcelDemasiadoLargaException : Exception;
