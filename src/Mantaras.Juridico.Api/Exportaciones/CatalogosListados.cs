using Mantaras.Juridico.Application.Features.Casos.Responses;
using Mantaras.Juridico.Application.Features.Clientes.Responses;
using Mantaras.Juridico.Application.Features.Cobro.Responses;
using Mantaras.Juridico.Application.Features.Expedientes.Responses;
using Mantaras.Juridico.Domain.Enums;

namespace Mantaras.Juridico.Api.Exportaciones;

// Catálogos de columnas de la exportación Excel. El orden de cada catálogo es el orden del archivo.
// Las predeterminadas reproducen el archivo anterior a la selección de columnas, en el mismo orden.
// Fuera de todo catálogo: ClaveSeguridadSocial, credenciales y datos de usuarios o sesión
// (no están en las respuestas de listado que se proyectan acá).
internal sealed record FilaCobro(
    AdministrativoCobroResponse Administrativo, JudicialCobroResponse? Judicial, EnvioCobroResponse? Envio);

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
        // Mismo criterio que GET /api/cobro sin incluirHistoricos: algún envío vigente (ni anulado ni retirado).
        new("enCobro", "En cobro", false, x => x.EnCobro ? "Sí" : "No"),
        new("fechaAlta", "Fecha de alta", false, x => HoraArgentina(x.FechaCreacion)),
        new("fechaModificacion", "Última modificación", false,
            x => x.FechaModificacion is { } fecha ? HoraArgentina(fecha) : null),
        new("estado", "Estado", true, x => Estado(x.Activo)));

    // Una fila por envío (con los datos del administrativo y del judicial repetidos), más una por
    // cada administrativo sin envíos visibles, con las columnas del envío vacías.
    public static readonly CatalogoExportacion<FilaCobro> Cobro = new(
        new("administrativo", "Administrativo", true, x => x.Administrativo.Titulo),
        new("numeroAnses", "N.º expediente ANSES", false, x => x.Administrativo.NumeroExpedienteAnses),
        new("numeroBeneficio", "N.º beneficio", false, x => x.Administrativo.NumeroBeneficio),
        new("tipoAdministrativo", "Tipo de administrativo", false, x => x.Administrativo.TipoExpedienteAdministrativoNombre),
        new("estadoAdministrativo", "Estado del administrativo", false, x => Estado(x.Administrativo.Activo)),
        new("clientes", "Clientes", true, x => Unir(x.Administrativo.Clientes.Select(c => c.NombreCompleto))),
        new("clientePrincipal", "Cliente principal", true,
            x => x.Administrativo.Clientes.FirstOrDefault(c => c.ClienteId == x.Administrativo.ClientePrincipalId)?.NombreCompleto),
        // Sin envío: los judiciales del administrativo, unidos.
        new("caratula", "Carátula judicial", true, x => DelJudicial(x, j => j.Caratula)),
        new("numeroExpediente", "N.º judicial", true, x => DelJudicial(x, j => j.NumeroExpediente)),
        new("juzgado", "Juzgado", false, x => DelJudicial(x, j => j.JuzgadoNombre)),
        new("estadoJudicial", "Estado del judicial", false, x => DelJudicial(x, j => Estado(j.Activo))),
        new("otrosAdministrativos", "Otros administrativos del judicial", false,
            x => x.Judicial is null ? null : Unir(x.Judicial.OtrosCasos.Select(c => c.Titulo))),
        new("documento", "Documento", true,
            x => x.Envio is null ? null : x.Envio.TipoDocumento == TipoDocumentoCobro.Cedula ? "Cédula" : "Oficio"),
        new("fechaEnvio", "Fecha de envío", true, x => x.Envio?.FechaEnvio),
        new("plazo", "Plazo", true, x => x.Envio is null ? null : x.Envio.Plazo?.Descripcion ?? "Plazo no registrado"),
        new("vencimiento", "Vencimiento", true, x => x.Envio?.FechaVencimiento),
        new("fechaAgenda", "Fecha en Agenda (referencia)", true,
            x => x.Envio is { FechaVencimiento: null } envio ? envio.FechaSeguimiento : null),
        new("diasParaSeguimiento", "Días para el seguimiento", false, x => (decimal?)x.Envio?.DiasParaSeguimiento),
        new("estadoSeguimiento", "Estado del seguimiento", true,
            x => x.Envio is null ? null : EstadoSeguimiento(x.Envio.EstadoSeguimiento)),
        new("estadoEnvio", "Estado del envío", true, x => x.Envio?.Estado.ToString()),
        new("registradoEl", "Registrado el", false, x => x.Envio is null ? null : HoraArgentina(x.Envio.FechaRegistro)),
        new("registradoPor", "Registrado por", false, x => x.Envio?.UsuarioRegistro),
        new("anuladoEl", "Anulado el", false,
            x => x.Envio?.FechaAnulacion is { } fecha ? HoraArgentina(fecha) : null),
        new("anuladoPor", "Anulado por", false, x => x.Envio?.UsuarioAnulacion),
        new("motivoAnulacion", "Motivo de anulación", false, x => x.Envio?.MotivoAnulacion),
        new("retiradoEl", "Retirado el", false,
            x => x.Envio?.FechaRetiro is { } fecha ? HoraArgentina(fecha) : null),
        new("retiradoPor", "Retirado por", false, x => x.Envio?.UsuarioRetiro));

    public static IReadOnlyList<FilaCobro> FilasCobro(IEnumerable<AdministrativoCobroResponse> administrativos) =>
        administrativos
            .SelectMany(administrativo =>
            {
                var filas = administrativo.Judiciales
                    .SelectMany(judicial => judicial.Envios.Select(envio => new FilaCobro(administrativo, judicial, envio)))
                    .ToArray();
                return filas.Length > 0 ? filas : [new FilaCobro(administrativo, null, null)];
            })
            .ToArray();

    private static string? DelJudicial(FilaCobro fila, Func<JudicialCobroResponse, string?> valor) =>
        fila.Judicial is { } judicial
            ? valor(judicial)
            : Unir(fila.Administrativo.Judiciales.Select(valor).OfType<string>());

    private static string EstadoSeguimiento(EstadoEntradaAgenda estado) =>
        estado == EstadoEntradaAgenda.EnCurso ? "En curso" : estado.ToString();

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
