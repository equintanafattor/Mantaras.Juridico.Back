using Microsoft.AspNetCore.Mvc.Filters;

namespace Mantaras.Juridico.Api.Middleware;

// Rutas del contrato anterior de cobro por judicial, conservadas para el frontend publicado
// mientras se despliega cobro por administrativo. Responden con Link rel="successor-version"
// y registran cada uso: cuando el log deja de mostrarlas, se pueden retirar.
// Ver docs/cobro-rutas-anteriores.md.
[AttributeUsage(AttributeTargets.Method)]
public sealed class RutaAnteriorCobroAttribute : ActionFilterAttribute
{
    public const string Categoria = "Mantaras.Juridico.Cobro.RutasAnteriores";

    // Solo cuenta como uso del contrato anterior si la acción lo indica (PUT con envioCobro).
    public string? SoloConArgumento { get; set; }

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (SoloConArgumento is { } nombre && !TieneEnvioCobro(context, nombre))
        {
            return;
        }

        var http = context.HttpContext;
        http.Response.Headers["Link"] = "</api/cobro>; rel=\"successor-version\"";

        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Categoria);
        logger.LogInformation(
            "Ruta anterior de cobro usada: {Metodo} {Ruta}",
            http.Request.Method,
            context.ActionDescriptor.AttributeRouteInfo?.Template
        );
    }

    private static bool TieneEnvioCobro(ActionExecutingContext context, string nombre) =>
        context.ActionArguments.TryGetValue(nombre, out var valor)
        && valor?.GetType().GetProperty("EnvioCobro")?.GetValue(valor) is not null;
}
