# Exportación Excel: selección de columnas

Rama `feat/excel-columnas`. Responde a la propuesta del frontend (`docs/brief-back-excel-columnas.md` en el frontend). **No está desplegado.** Se probó en local contra una base aislada de QA.

Aplica a Clientes, Administrativos y Judiciales. **Cobro conserva su archivo fijo** hasta que se integre su rediseño.

## Respuestas a las preguntas

1. **Formato del parámetro: clave repetida.** Se usa `columnas=dni&columnas=cuil`. No se acepta `columnas=a,b`: `"a,b"` se trata como una sola clave desconocida y devuelve `400`. Así nunca se ignora en silencio. `consultaExportacion` puede quedar como está.
2. **El catálogo lo expone backend.** Ver "Catálogo" más abajo. Cada listado tiene `GET .../exportar/columnas`, que devuelve clave, encabezado y si la columna es predeterminada, en el orden del archivo. Con eso el frontend puede dejar de duplicar las claves. Hoy coinciden exactamente con las de `src/lib/exportaciones/columnas.ts`.
3. **Hay encabezado de confirmación.** Toda descarga correcta de Clientes, Administrativos y Judiciales trae `X-Exportacion-Columnas` con las claves aplicadas, separadas por coma y en el orden del archivo. CORS lo expone junto a `Content-Disposition`. Si falta, el servidor no aplicó la selección: es una versión anterior o es Cobro.
4. **"En cobro" en Judiciales:** `Sí` cuando el judicial tiene un envío de cobro activo y **no retirado**. Es el mismo criterio por el que aparece en `GET /api/expedientes/cobro` sin `incluirRetirados`. No depende de que el judicial esté activo ni del estado del seguimiento. En cualquier otro caso vale `No`. Ojo: esta definición se va a revisar cuando se integre el rediseño de cobro por administrativo.

## Parámetro `columnas`

Se agrega a `GET /api/clientes/exportar`, `GET /api/casos/exportar` y `GET /api/expedientes/exportar`. No cambian los filtros, el orden, el límite de 5000 filas, los permisos ni los errores existentes.

| Consulta | Resultado |
| --- | --- |
| Sin `columnas` | El archivo de siempre: las columnas predeterminadas, en el mismo orden y con los mismos encabezados y valores. |
| `columnas=x&columnas=y` | Solo esas columnas, en el orden del catálogo. Se ignoran los duplicados y los espacios alrededor de la clave. |
| Alguna clave desconocida (se distinguen mayúsculas y minúsculas) | `400` `Exportacion.ColumnaDesconocida`. El mensaje nombra hasta cinco claves desconocidas. |
| `columnas` presente sin ninguna clave (`columnas=`, `columnas`, `columnas=%20`) | `400` `Exportacion.SinColumnas`. |
| Una clave válida junto a valores vacíos (`columnas=estado&columnas=`) | Exporta `estado`. Los vacíos se ignoran. |

La selección se valida **antes** de consultar la base. Sin sesión, la respuesta sigue siendo `401`.

`GET /api/expedientes/cobro/exportar` con `columnas` (cualquier valor) devuelve `400` `Exportacion.SeleccionNoDisponible`. Sin `columnas`, el archivo de Cobro no cambia.

## Catálogo

`GET /api/clientes/exportar/columnas`, `GET /api/casos/exportar/columnas` y `GET /api/expedientes/exportar/columnas`. Requieren sesión.

```json
[
  { "clave": "cliente", "encabezado": "Cliente", "predeterminada": true },
  { "clave": "dni", "encabezado": "DNI", "predeterminada": true }
]
```

`predeterminada: true` significa que la columna sale cuando no se envía `columnas`.

### Clientes

| Clave | Encabezado | Valor | Pred. |
| --- | --- | --- | :-: |
| cliente | Cliente | «Apellido, Nombre» | ✓ |
| dni | DNI | Dni | ✓ |
| cuil | CUIL | Cuil | ✓ |
| fechaNacimiento | Fecha de nacimiento | Fecha (dd/mm/aaaa) | |
| telefono | Teléfono | Telefono | ✓ |
| celular | Celular | Celular | ✓ |
| email | Correo electrónico | Email | ✓ |
| domicilio | Domicilio | Domicilio | |
| localidad | Localidad | Localidad | |
| provincia | Provincia | Provincia | |
| derivadoPor | Derivado por | Datos de la persona que derivó, no del cliente | |
| derivadoPorTelefono | Teléfono de quien derivó | Ídem | |
| derivadoPorEmail | Correo de quien derivó | Ídem | |
| fechaAlta | Fecha de alta | Fecha de carga en el sistema, en Buenos Aires (solo fecha) | |
| estado | Estado | Activo / Inactivo (baja lógica) | ✓ |

### Administrativos

| Clave | Encabezado | Valor | Pred. |
| --- | --- | --- | :-: |
| expedienteAdministrativo | Expediente administrativo | Titulo | ✓ |
| clientePrincipal | Cliente principal | Cliente con `EsPrincipal` | ✓ |
| dniPrincipal | DNI del principal | Dni de ese cliente | |
| cuilPrincipal | CUIL del principal | Cuil de ese cliente | |
| clientes | Clientes y participación | «Nombre (Participación)» separados por «; ». Participación: Titular, Cónyuge, Continuador, Heredero, Otro | |
| numeroExpedienteAnses | N.º expediente ANSES | NumeroExpedienteAnses | ✓ |
| numeroBeneficio | N.º beneficio | NumeroBeneficio | ✓ |
| tipoExpediente | Tipo de expediente | Nombre del tipo administrativo (catálogo) | ✓ |
| tipoBeneficio | Tipo de beneficio | TipoBeneficioNombre | ✓ |
| tipoTramite | Tipo de trámite | TipoTramite del administrativo | |
| fase | Fase | FaseInterna | ✓ |
| fechaAlta | Fecha de alta | Fecha y hora de carga, en Buenos Aires | |
| fechaModificacion | Última modificación | Fecha y hora en Buenos Aires, vacía si nunca se modificó | |
| estado | Estado | Activo / Inactivo | ✓ |

### Judiciales

| Clave | Encabezado | Valor | Pred. |
| --- | --- | --- | :-: |
| caratula | Carátula | Caratula | ✓ |
| numeroExpediente | N.º expediente | NumeroExpediente | ✓ |
| juzgado | Juzgado | JuzgadoNombre | ✓ |
| tipo | Tipo | Igual que hoy: `Principal`, `Incidente`, `Apelacion`, `Ejecucion` (sin tilde) | ✓ |
| estadoLegal | Estado legal | EstadoLegal | ✓ |
| fechaInicio | Fecha de inicio | FechaInicio | ✓ |
| tipoTramite | Tipo de trámite | TipoTramite del judicial (es otro campo que el del administrativo) | |
| clientes | Clientes | Clientes de todos sus administrativos, incluidos los dados de baja, separados por «; » | |
| clientePrincipal | Cliente principal | El principal inequívoco del listado. Vacío si no lo hay | |
| administrativos | Expedientes administrativos | Títulos de los administrativos vinculados, separados por «; » | |
| numeroBeneficio | **N.º beneficio (administrativos)** | Beneficios de los administrativos vinculados, sin repetir, separados por «; » | |
| enCobro | En cobro | Sí / No (ver respuesta 4) | |
| fechaAlta | Fecha de alta | Fecha y hora de carga, en Buenos Aires | |
| fechaModificacion | Última modificación | Fecha y hora en Buenos Aires | |
| estado | Estado | Activo / Inactivo | ✓ |

## Diferencias con la propuesta

- **Judiciales · `numeroBeneficio`:** el encabezado pasa a ser «N.º beneficio (administrativos)». El judicial no tiene beneficio propio: el valor sale de sus administrativos y un judicial compartido puede tener varios.
- **Judiciales · `tipo`:** decidido para esta entrega: se mantiene el texto anterior, sin tilde («Apelacion», «Ejecucion»), para no cambiar la exportación existente. Las tildes quedan para una entrega posterior.
- **Cobro:** no admite selección todavía y responde `400` en vez de ignorar el parámetro.
- **Datos de terceros:** las tres columnas `derivadoPor*` son datos personales de quien derivó al cliente, no del cliente.
- **Fuera del catálogo:** `ClaveSeguridadSocial`, contraseñas, tokens y cualquier dato de usuarios o sesión. Las columnas solo se proyectan desde las respuestas de listado, que no incluyen esos datos. Los montos de la hoja de resumen siguen fuera.

## Se mantiene

Límite de 5000 filas (`Exportacion.LimiteSuperado`), `Exportacion.CeldaDemasiadoLarga`, nombres de archivo, primera fila fija, autofiltro y `Cache-Control: no-store`. Todo texto se escribe como texto literal: un valor que empieza con `=`, `+`, `-` o `@` nunca se evalúa como fórmula. El generador escribe referencias de Excel también después de la Z (AA, AB… ZZ, AAA, hasta XFD). Hoy ningún listado supera las 15 columnas.

## Para activarlo en el frontend

Poner `seleccionEnServidor: true` en Clientes, Administrativos y Judiciales. Cobro sigue en `false`. Opcional: leer el catálogo del servidor y comprobar `X-Exportacion-Columnas` después de cada descarga.

## Verificación

Se hizo contra una base aislada de QA (PostgreSQL 18 en Docker, base `qa_excel_columnas`) con la API en entorno QA, sin user-secrets, en `http://localhost:5099`. No se usó la base local habitual ni la copia de producción.

- [`docs/qa/excel-columnas/verificar.mjs`](qa/excel-columnas/verificar.mjs) leyó **20 libros XLSX** con ExcelJS y comparó cada celda contra el listado paginado. Cubrió:
  - Los tres catálogos contra las claves del frontend.
  - El archivo sin `columnas` contra los encabezados anteriores.
  - Todas las columnas en desorden, con duplicados y con espacios; subconjuntos; vacíos junto a una válida.
  - Filtros `busqueda` y `soloActivos`.
  - Los siete casos de `400` y el `401` sin sesión.
  - Un judicial compartido por dos administrativos.
  - «En cobro» con envío vigente, retirado, sin envío y con el judicial dado de baja.
  - Valores con `=`, `+`, `-` y `@` sin fórmulas, y la clave de seguridad social ausente.
  - Cobro sin cambios y con selección rechazada.
  - El rol Usuario.
  - El límite: 5001 filas dan `400` y 5000 dan un libro completo.
- El script anterior, [`docs/qa/exportar-listados-excel/verificar.mjs`](qa/exportar-listados-excel/verificar.mjs), pasó sin cambios: el archivo sin selección no cambió.
- La solución compila sin advertencias y pasan los 227 tests con PostgreSQL aislado. Entre ellos, `LibroExcelTests`: letras de columna (A, Z, AA, AZ, BA, ZZ, AAA, XFD), los límites de rango, y un libro de 30 columnas con celdas hasta AD y autofiltro `A1:AD3`. Ese libro también se abrió con ExcelJS.

```text
QA_URL=http://localhost:5099 QA_LOGIN_FILE=<json fuera del repo> QA_EXCELJS=<ruta a exceljs> \
QA_DOCKER_CONTAINER=<contenedor de la base de QA> QA_DB=<base de QA> node docs/qa/excel-columnas/verificar.mjs
```

El script crea datos de prueba: nunca debe apuntarse a producción ni a una copia de producción.
