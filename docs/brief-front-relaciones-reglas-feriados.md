# Brief front: vincular judiciales, horas de reglas y feriados con ArgentinaDatos

Rama back: `feat/relaciones-reglas-feriados` (desde `main` en `fa97b85`). Sin commit todavía.
Convenciones de siempre: enums como string, fechas `yyyy-MM-dd`, fechas-hora ISO UTC, errores `ApiErrorResponse { errors: [{ code, message }] }`. Todos los endpoints requieren sesión.

## 1. Vincular un judicial existente desde un administrativo

Antes solo existía `PUT /api/expedientes/{id}`, que exige todos los datos del judicial y la lista completa de `casoIds`. Ahora hay una operación que agrega un solo vínculo.

`POST /api/casos/{casoId}/expedientes/{expedienteId}` (sin body)

| HTTP | Cuándo | Body |
|---|---|---|
| 201 | Se creó el vínculo. | `VinculoCasoExpedienteResponse` |
| 200 | El vínculo ya existía. No se duplica ni se modifica nada. | `VinculoCasoExpedienteResponse` con `creado: false` |
| 404 `Expedientes.NoEncontrado` | El judicial no existe. | |
| 400 `Expedientes.CasoNoEncontradoOInactivo` | El administrativo no existe o está dado de baja. | |
| 400 `Expedientes.PrincipalDuplicado` | El judicial es `Principal` y ese administrativo ya tiene otro principal. | |

```json
{
  "casoId": 423,
  "expedienteId": 552,
  "creado": true,
  "expediente": { "expedienteId": 552, "casos": [{ "casoId": 422, "...": "..." }, { "casoId": 423, "...": "..." }], "...": "ExpedienteResponse completo" }
}
```

- Solo inserta la fila del vínculo. Conserva los otros administrativos del judicial y no cambia sus datos ni su auditoría (`fechaModificacion` no se toca).
- Validaciones y permisos: los mismos que la edición del judicial. No se agregan restricciones por cliente. Un judicial dado de baja **no** se bloquea, igual que en el `PUT`. Para no ofrecerlos, filtrar el selector con `soloActivos=true`.
- Solicitudes simultáneas: los vínculos sobre el mismo administrativo se procesan de a uno. Ocho pedidos iguales crean un solo vínculo; uno responde 201 y los demás 200. Dos principales al mismo administrativo: uno se vincula y el otro recibe `PrincipalDuplicado`.
- El vínculo aparece en `GET /api/casos/{id}` (`expedientes[]`) y en `GET /api/expedientes/{id}` (`casos[]`).
- Selector de judiciales: `GET /api/expedientes?busqueda=&soloActivos=true&page=&pageSize=` (también admite `casoId` y `juzgadoId`). `busqueda` busca en número, carátula, juzgado, estado, observaciones, título del administrativo y nombre, apellido o DNI del cliente.

### Cliente en el listado de judiciales

Cada ítem de `GET /api/expedientes` es ahora un `ExpedienteListadoResponse`: los mismos campos de `ExpedienteResponse` más dos nuevos. Los demás campos, los filtros, el orden, la paginación y `totalItems` no cambian.

| Campo | Tipo | Descripción |
|---|---|---|
| `clientes` | `ClienteExpedienteCobroResponse[]` | Clientes distintos (por `clienteId`) de todos los administrativos del judicial, incluidos los dados de baja (`activo`). Nunca `null`: `[]` si no hay. Orden: primero los principales y después por apellido, nombre e id. |
| `clientePrincipalId` | `number \| null` | Principal resuelto con el mismo criterio que el listado de cobro. |

`ClienteExpedienteCobroResponse`: `{ clienteId, nombre, apellido, nombreCompleto ("Apellido, Nombre"), dni, cuil, activo, esPrincipal }`.

Criterio del principal (el mismo de `docs/brief-front-cobro-centrado-cliente.md`):

1. Si el judicial tiene un único cliente distinto, ese, aunque no esté marcado.
2. Si no, el único cliente distinto marcado `esPrincipal` en alguno de sus administrativos. Si el mismo cliente es principal en varios, cuenta una vez.
3. Si no, `null`: no hay clientes, o hay varios y ninguno o más de uno es principal. En ese caso hay que mostrar los vinculados sin elegir uno.

- Sin consultas por fila: la página con sus clientes sale en **una sola consulta SQL** (más la del total).
- Solo el listado trae estos campos. Crear, editar, el detalle por id y la respuesta de vincular siguen devolviendo `ExpedienteResponse` sin `clientes`.
- Ejemplo real (dos titulares en dos administrativos): `"clientePrincipalId": null, "clientes": [{ "nombreCompleto": "A, Ana", "esPrincipal": true, ... }, { "nombreCompleto": "C, Ana", "esPrincipal": true, ... }]`.

## 2. Hora de las reglas (`horaSugerida`)

**El problema era del backend y también del front.**

- Back: el conversor de `TimeOnly` de .NET 8 exige segundos. `"horaSugerida": "08:30"` respondía 400 y solo `"08:30:00"` funcionaba. No había restricción a horas en punto: los minutos se guardaban, se aplicaban y se usaban en los avisos.
- Corrección: un conversor JSON global que acepta `HH:mm`, `H:mm`, `HH:mm:ss` y fracciones. Vale para todos los campos de hora de la API, incluidos `horaInicio`, `horaFin` y `horaVencimiento` de las entradas.
- Respuesta: sin cambios, siempre `"HH:mm:ss"` (`"14:45:00"`).
- Formatos rechazados (400 con `$.horaSugerida`): `"0830"`, `"8.30"`, `"24:00"`, `"08:60"`.
- Verificado de punta a punta: una regla con `08:30`, aplicada desde el 01/03/2027 + 3 días corridos, genera la entrada con vencimiento 04/03/2027 a las `08:30:00`. Un aviso de 90 minutos queda programado a las 07:00 (hora de Buenos Aires).
- Cambiar la hora de la regla no recalcula entradas ni avisos ya generados; las aplicaciones nuevas usan la hora nueva. Las horas de las reglas existentes no se tocan: no hay migración de datos.

## 3. Feriados: el proveedor pasa a ArgentinaDatos

Fuente nueva: `GET https://api.argentinadatos.com/v1/feriados/{anio}` ([documentación](https://argentinadatos.com/docs/operations/get-feriados)). Los datos son de La Nación. Los términos de uso piden citar a ArgentinaDatos: `fuenteUrl` sirve para eso.

Los endpoints no cambian: vista previa, confirmación con huella y estado. Lo que cambia:

### Lo que devuelve ArgentinaDatos (verificado el 03/12/2026)

| Año | Respuesta |
|---|---|
| 2021–2027 | 200 con `[{ fecha, tipo, nombre }]`. 2027 trae 16 feriados y todavía no tiene puentes. |
| 2016–2020, 2028 en adelante | **404 `{"error":"Not found"}`** → `DiasInhabiles.AnioNoDisponible` |

- Tipos (`registrosFuente[].tipo`): `inamovible` y `trasladable` (feriados nacionales, en `items`), y `puente` (en `requierenRevision`, con el mismo motivo que los turísticos). Cualquier tipo desconocido también va a `requierenRevision` y nunca se importa sin marcarlo.
- ArgentinaDatos **no** publica los días no laborables por credo ni los feriados regionales (`especial`) que sí publicaba argentina.gob.ar. Por eso `requierenRevision` sale mucho más corto.
- No informa fecha de publicación: `fechaPublicacionFuente` llega siempre `null`. No se inventa.
- Una lista vacía, o una sin registros del año, se trata como `AnioNoDisponible`. Nunca cuenta como año cubierto.

### Errores (mismos códigos, textos más neutros)

| HTTP | `code` |
|---|---|
| 400 | `DiasInhabiles.DatosInvalidos` |
| 404 | `DiasInhabiles.AnioNoDisponible` (año sin datos) |
| 502 | `DiasInhabiles.FuenteInvalida` (formato inesperado, un registro ilegible, HTML en lugar de JSON) |
| 503 | `DiasInhabiles.FuenteNoDisponible` (timeout de 15 s, caída, error HTTP, 429) |
| 409 | `DiasInhabiles.VistaPreviaDesactualizada` |

### Campos nuevos

`FuenteFeriadosResponse` sigue siendo `{ codigo, nombre, url }`. Códigos: `argentinadatos.com` (nuevo) y `argentina.gob.ar` (anterior). El nombre sale **siempre del código guardado**, nunca del proveedor configurado, así que lo importado antes sigue mostrándose como argentina.gob.ar.

- `VistaPreviaImportacionFeriadosResponse.fuenteUltimaSincronizacion`: fuente de la última importación guardada del año (por ejemplo, argentina.gob.ar), o `null` si nunca se importó. `fuente` es la que se va a usar ahora.
- `EstadoCalendarioFeriadosResponse.sincronizaciones[]`: todas las confirmaciones, de la más reciente a la más antigua:
  ```json
  { "fuente": { "codigo": "argentinadatos.com", "nombre": "ArgentinaDatos (argentinadatos.com), con datos de La Nación", "url": "https://api.argentinadatos.com/v1/feriados/2027" },
    "fechaPublicacionFuente": null, "fechaSincronizacion": "2026-12-03T14:05:11.2Z", "usuarioSincronizacion": "QA",
    "creados": 16, "actualizados": 0, "existentes": 0, "conflictos": 0, "revisionIncluidos": 0 }
  ```
  `fuente`, `fechaPublicacionFuente` y `ultimaSincronizacion` de la raíz son los de la primera fila.
- `DiaInhabilResponse.fuenteNombre` y `DiaInhabilResponse.fuenteUrl`: `null` en los manuales. `fuenteUrl` es el **sitio** de la fuente (`https://argentinadatos.com` o `https://www.argentina.gob.ar/interior/feriados-nacionales`), no el recurso exacto del año: los registros no guardan esa URL. La URL exacta de cada importación está en `sincronizaciones[].fuente.url`.

### Qué pasa con lo importado con argentina.gob.ar

- No se borra, no se duplica y no se reetiqueta: cada día conserva su `fuente`, `descripcion` y `fechaSincronizacion`.
- Un importado de la otra fuente con distinta redacción (por ejemplo, "Año Nuevo" frente a "Año nuevo") queda `Existente`, no `Actualizable`. `motivo`: "Importado antes desde …; se conserva su descripción y su procedencia."
- Se mantienen las protecciones: un manual queda `Existente`, uno modificado a mano también, y uno desactivado o movido queda `Conflicto`.
- La huella ahora incluye la fuente. Volver a confirmar un año importado con argentina.gob.ar registra una sincronización nueva con ArgentinaDatos aunque no haya cambios, y la anterior queda en `sincronizaciones[]`. Reintentar con la misma huella sigue devolviendo `yaAplicada: true`. Lo mismo pasa si se pide otra vista previa sin cambios en la fuente ni en la base: sale la misma huella, la confirmación responde `yaAplicada: true` y no se agrega otra fila al historial (solo se registran confirmaciones que aplicaron algo nuevo o cambiaron la fuente).
- Cobertura: un año cuenta como cargado si se confirmó al menos una importación de cualquiera de las dos fuentes. Los años ya cubiertos siguen cubiertos sin reimportar.
- Los vencimientos ya generados no se recalculan, tampoco sus advertencias.
- No cambian los bloqueos entre importación y carga por rango.

### Diferencia de datos a revisar: 2025

argentina.gob.ar publica el feriado del 12/10/2025 trasladado al **viernes 10/10** (`trasladable`). ArgentinaDatos publica el viernes 10/10 como `puente` y el feriado en el domingo 12/10. Con 2025 ya importado, la reimportación conserva el 10/10 existente y solo agrega el 12/10 (un domingo). Con una base sin 2025 importado, el 10/10 quedaría en revisión y habría que marcarlo para que cuente como inhábil.

## Migraciones

`20261203135025_RegistrarHistorialSincronizacionFeriados`: crea `SincronizacionesCalendarioFeriados`, con una fila por confirmación. La migración copia a esa tabla el estado actual de cada calendario importado, con su fuente, URL y fecha de publicación originales. Solo agrega datos y no modifica ni borra nada. Se probó de punta a punta: bajar a `AgregarRetiroCobro`, cargar calendarios como los dejaba argentina.gob.ar, migrar e importar con ArgentinaDatos. La API la aplica sola al arrancar.

Para vínculos y horas no hay migraciones.

## Configuración

```json
"FeriadosNacionales": {
  "Proveedor": "argentinadatos.com",
  "TimeoutSegundos": 15,
  "ArgentinaDatos": { "UrlPlantilla": "https://api.argentinadatos.com/v1/feriados/{anio}" }
}
```

Son los valores por defecto y además quedan explícitos en `src/Mantaras.Juridico.Api/appsettings.json`, que ya no apunta a argentina.gob.ar. No hace falta ninguna variable en Railway. `"Proveedor": "argentina.gob.ar"` vuelve al proveedor anterior, que usa `FeriadosNacionales:UrlPlantilla`. Un valor inválido impide arrancar la API.

## Verificado (base aislada `mantaras_juridico_test_relaciones`)

- Cliente en el listado: pruebas de base del criterio (principal con secundario, dos titulares, el mismo principal en dos administrativos, sin clientes, único cliente sin marca, cliente inactivo), una sola consulta SQL y paginación sin repetidos. Por HTTP: principal claro → `clientePrincipalId`; dos titulares → `null` con ambos clientes; búsqueda por DNI; las respuestas de crear y vincular no traen `clientes`.
- Suite completa: **189/189**, con las pruebas de base incluidas. Son nuevas: vínculos (ambas fichas, idempotencia, 8 pedidos simultáneos, dos principales simultáneos, validaciones), horas con minutos (JSON, base, aplicación, avisos, edición sin recálculo), lectura de respuestas reales de ArgentinaDatos (2025–2027, 404, vacía, inválidas, timeout real, URL configurable) y transición desde argentina.gob.ar.
- Por HTTP contra la API levantada con esa base y ArgentinaDatos real: vínculo 201/200/404/400 y visible en ambas fichas; regla `"08:30"` → 201 `"08:30:00"` y entrada a las `08:30:00`; `"0830"` → 400; vista previa 2028 → 404; 2027 → 16 nuevos, confirmación, reintento `yaAplicada: true` y huella vieja → 409; estado con `sincronizaciones[]`; día con `fuenteNombre` y `fuenteUrl`.
- `dotnet ef migrations has-pending-model-changes`: sin cambios pendientes. La migración baja y sube bien.

## Pendiente o a decidir

- 2027 en ArgentinaDatos todavía no tiene puentes. Si se decretan, aparecen en una reimportación como revisión.
- La documentación de ArgentinaDatos declara años de 2016 a 2026, pero en la práctica responde 2021–2027. No documenta los tipos ni los errores: el comportamiento de arriba es el observado.
