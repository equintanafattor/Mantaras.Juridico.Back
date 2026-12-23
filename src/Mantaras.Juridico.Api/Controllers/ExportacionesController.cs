using Mantaras.Juridico.Api.Contracts;
using Mantaras.Juridico.Api.Exportaciones;
using Mantaras.Juridico.Api.Middleware;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Casos.Requests;
using Mantaras.Juridico.Application.Features.Casos.Services;
using Mantaras.Juridico.Application.Features.Clientes.Requests;
using Mantaras.Juridico.Application.Features.Clientes.Services;
using Mantaras.Juridico.Application.Features.Cobro.Requests;
using Mantaras.Juridico.Application.Features.Cobro.Services;
using Mantaras.Juridico.Application.Features.Expedientes.Requests;
using Mantaras.Juridico.Application.Features.Expedientes.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace Mantaras.Juridico.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class ExportacionesController(
    IClientesService clientes, ICasosService casos, IExpedientesService expedientes, ICobroService cobro)
    : ControllerBase
{
    private const int MaxFilas = 5_000;

    public const string EncabezadoColumnas = "X-Exportacion-Columnas";
    private const string ParametroColumnas = "columnas";

    [HttpGet("clientes/exportar")]
    public async Task<IActionResult> ExportarClientes(
        [FromQuery] BuscarClientesRequest request, CancellationToken cancellationToken)
    {
        if (Seleccionar(CatalogosListados.Clientes, out var columnas) is { } error) return error;
        request.PrepararExportacion(MaxFilas);
        var resultados = await clientes.BuscarAsync(request, cancellationToken);
        return Exportar("Clientes", "clientes", resultados, columnas, cancellationToken);
    }

    [HttpGet("casos/exportar")]
    public async Task<IActionResult> ExportarCasos(
        [FromQuery] BuscarCasosRequest request, CancellationToken cancellationToken)
    {
        if (Seleccionar(CatalogosListados.Administrativos, out var columnas) is { } error) return error;
        request.PrepararExportacion(MaxFilas);
        var resultados = await casos.BuscarAsync(request, cancellationToken);
        return Exportar("Administrativos", "expedientes-administrativos", resultados, columnas, cancellationToken);
    }

    [HttpGet("expedientes/exportar")]
    public async Task<IActionResult> ExportarJudiciales(
        [FromQuery] BuscarExpedientesRequest request, CancellationToken cancellationToken)
    {
        if (Seleccionar(CatalogosListados.Judiciales, out var columnas) is { } error) return error;
        request.PrepararExportacion(MaxFilas);
        var resultados = await expedientes.BuscarAsync(request, cancellationToken);
        return Exportar("Judiciales", "expedientes-judiciales", resultados, columnas, cancellationToken);
    }

    [HttpGet("clientes/exportar/columnas")]
    public IActionResult ColumnasClientes() => Ok(Describir(CatalogosListados.Clientes));

    [HttpGet("casos/exportar/columnas")]
    public IActionResult ColumnasCasos() => Ok(Describir(CatalogosListados.Administrativos));

    [HttpGet("expedientes/exportar/columnas")]
    public IActionResult ColumnasJudiciales() => Ok(Describir(CatalogosListados.Judiciales));

    // Contrato anterior: archivo fijo, una fila por judicial. Reemplazo: GET /api/cobro/exportar.
    [HttpGet("expedientes/cobro/exportar")]
    [RutaAnteriorCobro]
    public async Task<IActionResult> ExportarCobroAnterior(
        [FromQuery] BuscarExpedientesCobroRequest request, CancellationToken cancellationToken)
    {
        // Este archivo es fijo: una selección no se ignora en silencio.
        if (Request.Query.ContainsKey(ParametroColumnas))
        {
            return Error("Exportacion.SeleccionNoDisponible",
                "Este listado todavía no admite elegir columnas. Exportalo sin selección.");
        }

        request.PrepararExportacion(MaxFilas);
        var resultados = await expedientes.BuscarCobroAsync(request, cancellationToken);
        return Exportar("Cobro", "expedientes-de-cobro", resultados,
            ["Clientes", "Cliente principal", "Carátula", "N.º expediente", "Documento", "Fecha de envío",
                "Vencimiento", "Fecha en Agenda (referencia)", "Estado del seguimiento", "Estado del judicial",
                "Retirado de cobro", "Fecha de retiro", "Retirado por"],
            item =>
            {
                var envio = item.EnvioCobro;
                var principal = item.Clientes.FirstOrDefault(cliente => cliente.ClienteId == item.ClientePrincipalId);
                return [CatalogosListados.Unir(item.Clientes.Select(cliente => cliente.NombreCompleto)), principal?.NombreCompleto,
                    item.Caratula, item.NumeroExpediente, envio.TipoDocumento.ToString() == "Cedula" ? "Cédula" : "Oficio",
                    envio.FechaEnvio, envio.FechaVencimiento, envio.FechaVencimiento == null ? envio.FechaSeguimiento : null,
                    envio.EstadoSeguimiento.ToString() == "EnCurso" ? "En curso" : envio.EstadoSeguimiento.ToString(),
                    CatalogosListados.Estado(item.Activo), envio.Retirado ? "Sí" : "No",
                    envio.FechaRetiro.HasValue ? CatalogosListados.HoraArgentina(envio.FechaRetiro.Value) : null, envio.UsuarioRetiro];
            }, cancellationToken);
    }

    [HttpGet("cobro/exportar/columnas")]
    public IActionResult ColumnasCobro() => Ok(Describir(CatalogosListados.Cobro));

    // Mismos filtros que GET /api/cobro. El límite de 5.000 cuenta administrativos y filas (envíos).
    [HttpGet("cobro/exportar")]
    public async Task<IActionResult> ExportarCobro(
        [FromQuery] BuscarCobroRequest request, CancellationToken cancellationToken)
    {
        if (Seleccionar(CatalogosListados.Cobro, out var columnas) is { } error) return error;
        request.PrepararExportacion(MaxFilas);
        var resultados = await cobro.BuscarAsync(request, cancellationToken);
        var filas = CatalogosListados.FilasCobro(resultados.Items);
        var pagina = new PagedResponse<FilaCobro>
        {
            Items = filas,
            Page = 1,
            PageSize = resultados.PageSize,
            TotalItems = Math.Max(resultados.TotalItems, filas.Count),
        };
        return Exportar("Cobro", "cobro", pagina, columnas, cancellationToken);
    }

    private IActionResult Exportar<T>(
        string hoja, string prefijo, PagedResponse<T> resultados, IReadOnlyList<ColumnaExportacion<T>> columnas,
        CancellationToken cancellationToken)
    {
        var respuesta = Exportar(hoja, prefijo, resultados,
            columnas.Select(columna => columna.Encabezado).ToArray(),
            item => columnas.Select(columna => columna.Valor(item)).ToArray(), cancellationToken);
        if (respuesta is FileStreamResult)
        {
            Response.Headers[EncabezadoColumnas] = string.Join(",", columnas.Select(columna => columna.Clave));
        }
        return respuesta;
    }

    private IActionResult Exportar<T>(
        string hoja, string prefijo, PagedResponse<T> resultados, string[] columnas,
        Func<T, object?[]> proyectar, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (resultados.Items.Count > MaxFilas || resultados.TotalItems > MaxFilas)
        {
            return Error("Exportacion.LimiteSuperado",
                "La exportación admite hasta 5000 resultados. Acotá la búsqueda o aplicá más filtros.");
        }

        try
        {
            var fecha = CriteriosAgenda.Hoy().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var archivo = LibroExcel.Crear(hoja, columnas, resultados.Items, proyectar, cancellationToken);
            Response.Headers.CacheControl = "no-store";
            return File(archivo, LibroExcel.Mime, $"{prefijo}-{fecha}.xlsx");
        }
        catch (CeldaExcelDemasiadoLargaException)
        {
            return Error("Exportacion.CeldaDemasiadoLarga",
                "Un valor supera los 32767 caracteres que admite una celda de Excel. Acotá la búsqueda.");
        }
    }

    private BadRequestObjectResult Error(string codigo, string mensaje) =>
        BadRequest(new ApiErrorResponse { Errors = [new() { Code = codigo, Message = mensaje }] });

    // Sin `columnas` en la consulta: predeterminadas. Con `columnas` (aunque vacío): selección explícita.
    private BadRequestObjectResult? Seleccionar<T>(
        CatalogoExportacion<T> catalogo, out IReadOnlyList<ColumnaExportacion<T>> columnas)
    {
        var pedidas = Request.Query.TryGetValue(ParametroColumnas, out var valores)
            ? valores.ToArray()
            : null;
        return catalogo.Seleccionar(pedidas, out columnas) is { } error ? Error(error.Codigo, error.Mensaje) : null;
    }

    private static IEnumerable<ColumnaExportacionResponse> Describir<T>(CatalogoExportacion<T> catalogo) =>
        catalogo.Columnas.Select(columna =>
            new ColumnaExportacionResponse(columna.Clave, columna.Encabezado, columna.Predeterminada));
}
