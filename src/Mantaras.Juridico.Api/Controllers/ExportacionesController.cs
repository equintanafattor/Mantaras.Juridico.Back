using Mantaras.Juridico.Api.Contracts;
using Mantaras.Juridico.Api.Exportaciones;
using Mantaras.Juridico.Application.Common.Pagination;
using Mantaras.Juridico.Application.Features.Agenda;
using Mantaras.Juridico.Application.Features.Casos.Requests;
using Mantaras.Juridico.Application.Features.Casos.Services;
using Mantaras.Juridico.Application.Features.Clientes.Requests;
using Mantaras.Juridico.Application.Features.Clientes.Services;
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
    IClientesService clientes, ICasosService casos, IExpedientesService expedientes) : ControllerBase
{
    private const int MaxFilas = 5_000;
    private static readonly TimeZoneInfo ZonaArgentina = TimeZoneInfo.FindSystemTimeZoneById(
        "America/Argentina/Buenos_Aires");

    [HttpGet("clientes/exportar")]
    public async Task<IActionResult> ExportarClientes(
        [FromQuery] BuscarClientesRequest request, CancellationToken cancellationToken)
    {
        request.PrepararExportacion(MaxFilas);
        var resultados = await clientes.BuscarAsync(request, cancellationToken);
        return Exportar("Clientes", "clientes", resultados,
            ["Cliente", "DNI", "CUIL", "Teléfono", "Celular", "Correo electrónico", "Estado"],
            item => [item.NombreCompleto, item.Dni, item.Cuil, item.Telefono, item.Celular, item.Email,
                Estado(item.Activo)], cancellationToken);
    }

    [HttpGet("casos/exportar")]
    public async Task<IActionResult> ExportarCasos(
        [FromQuery] BuscarCasosRequest request, CancellationToken cancellationToken)
    {
        request.PrepararExportacion(MaxFilas);
        var resultados = await casos.BuscarAsync(request, cancellationToken);
        return Exportar("Administrativos", "expedientes-administrativos", resultados,
            ["Expediente administrativo", "Cliente principal", "N.º expediente ANSES", "N.º beneficio",
                "Tipo de expediente", "Tipo de beneficio", "Fase", "Estado"],
            item => [item.Titulo, item.Clientes.FirstOrDefault(cliente => cliente.EsPrincipal)?.NombreCompleto,
                item.NumeroExpedienteAnses, item.NumeroBeneficio, item.TipoExpedienteAdministrativoNombre,
                item.TipoBeneficioNombre, item.FaseInterna, Estado(item.Activo)], cancellationToken);
    }

    [HttpGet("expedientes/exportar")]
    public async Task<IActionResult> ExportarJudiciales(
        [FromQuery] BuscarExpedientesRequest request, CancellationToken cancellationToken)
    {
        request.PrepararExportacion(MaxFilas);
        var resultados = await expedientes.BuscarAsync(request, cancellationToken);
        return Exportar("Judiciales", "expedientes-judiciales", resultados,
            ["Carátula", "N.º expediente", "Juzgado", "Tipo", "Estado legal", "Fecha de inicio", "Estado"],
            item => [item.Caratula, item.NumeroExpediente, item.JuzgadoNombre, item.TipoExpediente.ToString(),
                item.EstadoLegal, item.FechaInicio, Estado(item.Activo)], cancellationToken);
    }

    [HttpGet("expedientes/cobro/exportar")]
    public async Task<IActionResult> ExportarCobro(
        [FromQuery] BuscarExpedientesCobroRequest request, CancellationToken cancellationToken)
    {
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
                return [UnirClientes(item.Clientes.Select(cliente => cliente.NombreCompleto)), principal?.NombreCompleto,
                    item.Caratula, item.NumeroExpediente, envio.TipoDocumento.ToString() == "Cedula" ? "Cédula" : "Oficio",
                    envio.FechaEnvio, envio.FechaVencimiento, envio.FechaVencimiento == null ? envio.FechaSeguimiento : null,
                    envio.EstadoSeguimiento.ToString() == "EnCurso" ? "En curso" : envio.EstadoSeguimiento.ToString(),
                    Estado(item.Activo), envio.Retirado ? "Sí" : "No",
                    envio.FechaRetiro.HasValue ? HoraArgentina(envio.FechaRetiro.Value) : null, envio.UsuarioRetiro];
            }, cancellationToken);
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

    private static string Estado(bool activo) => activo ? "Activo" : "Inactivo";

    private static DateTime HoraArgentina(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, ZonaArgentina);

    private static string? UnirClientes(IEnumerable<string> nombres)
    {
        var texto = string.Join("; ", nombres);
        return texto.Length == 0 ? null : texto;
    }

}
