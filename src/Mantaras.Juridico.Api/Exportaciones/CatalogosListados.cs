using Mantaras.Juridico.Application.Features.Casos.Responses;
using Mantaras.Juridico.Application.Features.Clientes.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Api.Exportaciones;

// Catálogos de columnas de la exportación Excel. El orden de cada catálogo es el orden del archivo.
// Las predeterminadas reproducen el archivo anterior a la selección de columnas, en el mismo orden.
// Fuera de todo catálogo: ClaveSeguridadSocial, credenciales y datos de usuarios o sesión
// (no están en las respuestas de listado que se proyectan acá).
internal static class CatalogosListados
{
    private static readonly TimeZoneInfo ZonaArgentina = TimeZoneInfo.FindSystemTimeZoneById(
        "America/Argentina/Buenos_Aires");

    public static readonly CatalogoExportacion<ClienteResponse> Clientes = new(
        new("cliente", "Cliente", true, x => x.NombreCompleto),
        new("dni", "DNI", true, x => x.Dni),
        new("cuil", "CUIL", true, x => x.Cuil),
        new("fechaNacimiento", "Fecha de nacimiento", false,
            x => x.FechaNacimiento is { } fecha ? DateOnly.FromDateTime(fecha) : null),
        new("telefono", "Teléfono", true, x => x.Telefono),
        new("celular", "Celular", true, x => x.Celular),
        new("email", "Correo electrónico", true, x => x.Email),
        new("domicilio", "Domicilio", false, x => x.Domicilio),
        new("localidad", "Localidad", false, x => x.Localidad),
        new("provincia", "Provincia", false, x => x.Provincia),
        new("derivadoPor", "Derivado por", false, x => x.DerivadoPor),
        new("derivadoPorTelefono", "Teléfono de quien derivó", false, x => x.DerivadoPorTelefono),
        new("derivadoPorEmail", "Correo de quien derivó", false, x => x.DerivadoPorEmail),
        new("fechaAlta", "Fecha de alta", false, x => DateOnly.FromDateTime(HoraArgentina(x.FechaCreacion))),
        new("estado", "Estado", true, x => Estado(x.Activo)));

    public static readonly CatalogoExportacion<CasoResponse> Administrativos = new(
        new("expedienteAdministrativo", "Expediente administrativo", true, x => x.Titulo),
        new("clientePrincipal", "Cliente principal", true, x => Principal(x)?.NombreCompleto),
        new("dniPrincipal", "DNI del principal", false, x => Principal(x)?.Dni),
        new("cuilPrincipal", "CUIL del principal", false, x => Principal(x)?.Cuil),
        new("clientes", "Clientes y participación", false,
            x => Unir(x.Clientes.Select(c => $"{c.NombreCompleto} ({Participacion(c.TipoParticipacion)})"))),
        new("numeroExpedienteAnses", "N.º expediente ANSES", true, x => x.NumeroExpedienteAnses),
        new("numeroBeneficio", "N.º beneficio", true, x => x.NumeroBeneficio),
        new("tipoExpediente", "Tipo de expediente", true, x => x.TipoExpedienteAdministrativoNombre),
        new("tipoBeneficio", "Tipo de beneficio", true, x => x.TipoBeneficioNombre),
        new("tipoTramite", "Tipo de trámite", false, x => x.TipoTramite),
        new("fase", "Fase", true, x => x.FaseInterna),
        new("fechaAlta", "Fecha de alta", false, x => HoraArgentina(x.FechaCreacion)),
        new("fechaModificacion", "Última modificación", false,
            x => x.FechaModificacion is { } fecha ? HoraArgentina(fecha) : null),
        new("estado", "Estado", true, x => Estado(x.Activo)));

    public static readonly CatalogoExportacion<ExpedienteListadoResponse> Judiciales = new(
        new("caratula", "Carátula", true, x => x.Caratula),
        new("numeroExpediente", "N.º expediente", true, x => x.NumeroExpediente),
        new("juzgado", "Juzgado", true, x => x.JuzgadoNombre),
        // Se conserva el texto del archivo anterior (TipoExpediente.ToString()). Ver contrato.
        new("tipo", "Tipo", true, x => x.TipoExpediente.ToString()),
        new("estadoLegal", "Estado legal", true, x => x.EstadoLegal),
        new("fechaInicio", "Fecha de inicio", true, x => x.FechaInicio),
        new("tipoTramite", "Tipo de trámite", false, x => x.TipoTramite),
        // Clientes de todos los administrativos del judicial, incluidos los dados de baja.
        new("clientes", "Clientes", false, x => Unir(x.Clientes.Select(c => c.NombreCompleto))),
        new("clientePrincipal", "Cliente principal", false,
            x => x.Clientes.FirstOrDefault(c => c.ClienteId == x.ClientePrincipalId)?.NombreCompleto),
        new("administrativos", "Expedientes administrativos", false, x => Unir(x.Casos.Select(c => c.Titulo))),
        // El beneficio es del administrativo, no del judicial: se listan los de sus administrativos.
        new("numeroBeneficio", "N.º beneficio (administrativos)", false,
            x => Unir(x.Casos.Select(c => c.NumeroBeneficio).OfType<string>()
                .Where(numero => numero.Length > 0).Distinct(StringComparer.Ordinal))),
        // Mismo criterio que GET /api/expedientes/cobro sin incluirRetirados: envío activo y no retirado.
        new("enCobro", "En cobro", false, x => x.EnvioCobro is { Retirado: false } ? "Sí" : "No"),
        new("fechaAlta", "Fecha de alta", false, x => HoraArgentina(x.FechaCreacion)),
        new("fechaModificacion", "Última modificación", false,
            x => x.FechaModificacion is { } fecha ? HoraArgentina(fecha) : null),
        new("estado", "Estado", true, x => Estado(x.Activo)));

    public static string Estado(bool activo) => activo ? "Activo" : "Inactivo";

    public static DateTime HoraArgentina(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ZonaArgentina);

    public static string? Unir(IEnumerable<string> valores)
    {
        var texto = string.Join("; ", valores);
        return texto.Length == 0 ? null : texto;
    }

    private static CasoClienteResponse? Principal(CasoResponse caso) =>
        caso.Clientes.FirstOrDefault(cliente => cliente.EsPrincipal);

    private static string Participacion(TipoParticipacionCliente tipo) => tipo switch
    {
        TipoParticipacionCliente.Titular => "Titular",
        TipoParticipacionCliente.Conyuge => "Cónyuge",
        TipoParticipacionCliente.Continuador => "Continuador",
        TipoParticipacionCliente.Heredero => "Heredero",
        TipoParticipacionCliente.Otro => "Otro",
        _ => tipo.ToString(),
    };
}
