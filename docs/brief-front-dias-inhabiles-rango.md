# Brief front: carga de días inhábiles por rango

Rama back: `feat/dias-inhabiles-rango` (desde `main` en `cf25826`). **No tiene migración ni configuración nueva.**

Convenciones de siempre: enums como string, fechas `yyyy-MM-dd`. Requiere sesión, con los mismos permisos que el alta individual: puede usarlo cualquier usuario autenticado.

## Solicitud

`POST /api/dias-inhabiles/rango`

```json
{ "fechaDesde": "2027-01-01", "fechaHasta": "2027-01-31", "descripcion": "Feria judicial" }
```

| Campo | Reglas |
|---|---|
| `fechaDesde`, `fechaHasta` | Obligatorias y **ambas incluidas**. Pueden ser iguales. Desde no puede ser posterior a hasta. |
| Largo del rango | Hasta **366 días, contando ambas fechas**. Puede cruzar meses y años. |
| `descripcion` | Obligatoria, hasta 300 caracteres. Se quitan los espacios de los extremos antes de medir y guardar. |

- Se crea un registro por día, **también sábados y domingos**, activo y con origen `Manual`.
- Las fechas que ya tienen un registro no cambian, sean manuales o importadas. Las inactivas **no se reactivan**. Para reactivar una, se usa `PATCH /api/dias-inhabiles/{id}/reactivar`, como hasta ahora.
- Es todo o nada: si algo falla, no se guarda ningún día.

## Respuesta 200

Siempre es `200`, aunque no se agregue ningún día. Respuesta real, con el 5/1 activo y el 6/1 inactivo antes de la carga:

```json
{
  "fechaDesde": "2027-01-01",
  "fechaHasta": "2027-01-31",
  "totalDias": 31,
  "agregados": 29,
  "omitidosActivos": 1,
  "omitidosInactivos": 1,
  "omitidos": [
    { "diaInhabilId": 1, "fecha": "2027-01-05", "descripcion": "Asueto",
      "activo": true, "origen": "Manual", "motivo": "YaExiste" },
    { "diaInhabilId": 2, "fecha": "2027-01-06", "descripcion": "Reyes",
      "activo": false, "origen": "Manual", "motivo": "Inactivo" }
  ]
}
```

- `totalDias` = `agregados` + `omitidosActivos` + `omitidosInactivos`.
- `omitidos` trae **todas** las fechas omitidas, ordenadas por fecha, con los datos del registro existente. Los días agregados son los del rango que no están en `omitidos`.
- `origen`: `Manual` | `FeriadoNacional`.

| `motivo` | Significado | Contador |
|---|---|---|
| `YaExiste` | Ya hay un día inhábil activo. Se conserva como está. | `omitidosActivos` |
| `Inactivo` | Hay un registro inactivo. No se reactivó, así que **la fecha sigue sin contar como inhábil** (salvo que sea fin de semana). Mostrarlo aparte. | `omitidosInactivos` |

## Reintentos y solicitudes simultáneas

- **Repetir la solicitud** no crea ni modifica nada, aunque cambie la descripción: devuelve `200` con `agregados: 0` y todas las fechas en `omitidos`. Si la respuesta de la primera se perdió, el reintento no distingue los días que creó esa solicitud de los que ya existían.
- **Dos rangos a la vez**, iguales o superpuestos: se procesan de a uno. El segundo informa como omitidas las fechas que creó el primero.
- **Un alta, edición, baja o reactivación en curso** en otra sesión: el rango la espera y después informa cómo quedó cada fecha. Que otra operación haya cargado la misma fecha **no da `409`** en este endpoint.
- **Si el rango empieza primero**, los demás cambios esperan a que termine. Un alta individual en una de esas fechas devuelve el `409 DiasInhabiles.FechaDuplicada` de siempre. Las lecturas no esperan.

### Con una importación de feriados

| Orden | Resultado |
|---|---|
| **La importación empezó a guardar primero** | El rango espera. Los feriados importados conservan su descripción y origen, y figuran en `omitidos` como `YaExiste`. |
| **El rango primero, y agrega algún feriado que la importación iba a crear** | La importación espera y devuelve `409 VistaPreviaDesactualizada`. No importa nada, tampoco los feriados que no se superponen. Hay que pedir otra vista previa: al confirmarla se importa el resto, sin cambiar los días del rango. |
| **El rango primero, sin agregar ninguna de esas fechas** | Si la importación ya había comparado sus datos y solo espera para guardar, después se aplica normalmente. Si los compara después de que termina el rango, vale la regla de «Vista previa abierta» (abajo). |

## Errores

**Los errores de validación usan `ValidationProblemDetails`, no `DiasInhabiles.DatosInvalidos`.** `errors` es un objeto con los mensajes de cada campo:

```json
{
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "FechaHasta": ["La fecha desde no puede ser posterior a la fecha hasta."] }
}
```

También trae `type` y `traceId`. Las claves empiezan con mayúscula.

| Caso | Clave | Mensaje |
|---|---|---|
| Falta desde, es `null` o es `0001-01-01` | `FechaDesde` | Ingresá una fecha desde válida. |
| Falta hasta, es `null` o es `0001-01-01` | `FechaHasta` | Ingresá una fecha hasta válida. |
| Desde posterior a hasta | `FechaHasta` | La fecha desde no puede ser posterior a la fecha hasta. |
| Más de 366 días | `FechaHasta` | El rango no puede superar los 366 días, contando ambas fechas. |
| Descripción faltante, `null` o solo con espacios | `Descripcion` | La descripción es obligatoria. |
| Descripción de más de 300 caracteres | `Descripcion` | La descripción no puede superar los 300 caracteres. |

**Fechas vacías o inexistentes** (`""`, `"2027-02-30"`): también dan `400`, pero con claves `request` y `$.fechaDesde` o `$.fechaHasta`, y mensajes técnicos en inglés. No mostrarlos: conviene validar antes de enviar y mandar `null` si la fecha está vacía.

| HTTP | Cuándo |
|---|---|
| 401 | Sin sesión. El cuerpo viene vacío. |
| 500 | `General.ErrorInterno`, en el formato `{ "errors": [{ "code", "message" }] }`. Si falla la carga, se revierte todo. Se puede reintentar sin riesgo de duplicar. |

## Efecto en el resto del sistema

- **Alta individual, edición, baja y reactivación:** mismo contrato y mismas reglas.
- **Cálculos:** no cambian. Los próximos cálculos en días hábiles saltean los días cargados; los fines de semana cargados no se descuentan dos veces. **Los vencimientos ya generados no se recalculan.**
- **Cobertura:** cargar un rango no marca el año como importado. Si falta importar el calendario oficial, la advertencia `AnioSinCalendario` se mantiene.
- **Importación de feriados posterior:** si un feriado cae en un día ya cargado por rango, figura como `Existente` y conserva la descripción y el origen `Manual`. Para que figure como feriado nacional (por ejemplo, el 1/1), hay que importar el calendario **antes** de cargar la feria.
- **Vista previa abierta:** si el rango agrega una fecha incluida en ella, confirmarla devuelve `409 VistaPreviaDesactualizada`. Hay que volver a pedirla.
- **Listado:** después de cargar, hay que volver a pedir `GET /api/dias-inhabiles`. Su `pageSize` máximo sigue siendo 100: si el año tiene más días, hay que recorrer las páginas para mostrar el calendario completo. Las fechas inactivas solo vienen con `soloActivos=false`.

## Pruebas

Se hicieron en un PostgreSQL 18 temporal, separado del servicio y de la base de desarrollo. El código de `src` no cambió desde la validación del front.

- **Build** sin advertencias ni errores. **Tests: 121 de 121, ninguno omitido** (90 anteriores, 26 de la carga por rango y 5 de rango e importación simultáneos).
- **Rangos:** entre meses con 29 de febrero, entre años, un solo día, fines de semana y límite de 366 días.
- **Fechas existentes:** manuales e importadas, activas e inactivas. Se compararon todos sus campos antes y después.
- **Repetición y concurrencia:** 10 cargas simultáneas, iguales y superpuestas; un alta y una baja en curso al iniciar la carga; y un alta individual durante la carga. En los tres últimos casos se comprobó que la otra operación espera.
- **Rollback:** error de la base en una fecha del medio del rango, y error al confirmar con los 31 días ya escritos. No quedó nada guardado. Después del primero, además, se repitió la carga con éxito.
- **Cálculos:** el vencimiento anterior no cambia y el nuevo saltea la feria.
- **API real, por HTTP:** caso normal, repetición, `401`, `409` del alta individual y los `400` de la tabla, salvo la fecha `0001-01-01` y los casos de descripción con solo espacios o de más de 300 caracteres, que cubren los tests del validador. También se probó una fecha vacía y una inexistente en `fechaDesde`.

### Rango e importación simultáneos (01/12/2026)

Los tests están en `RangoConImportacionSimultaneaTests`. Usan los servicios, las transacciones y los bloqueos reales, con el calendario 2026 de los archivos de prueba en lugar de la fuente externa.

- **Orden controlado, 4 tests:** se pausa la primera operación con todo escrito y sin confirmar, y se comprueba en `pg_locks` que la otra espera.
  - Importación primero, con un rango de todo el año y un día de revisión incluido.
  - Rango primero, superpuesto con parte de los feriados a crear.
  - Rango primero, cuando los feriados nacionales superpuestos ya existían.
  - Rango primero, en un mes sin feriados nacionales.
- **Sin pausas, 1 test:** 40 vueltas con dos rangos superpuestos y una importación a la vez, con distintas demoras de inicio. En tres corridas seguidas (120 vueltas), la importación se aplicó completa 39 veces y se rechazó completa 81, siempre con `VistaPreviaDesactualizada`.
- **Registros previos:** en todos los tests, salvo el del mes sin feriados, había manuales e importados, activos e inactivos, en feriados y en días comunes. Los importados tenían cambios manuales. Se compararon todos sus campos: ninguno cambió.
- **Resultado:** sin fechas duplicadas, registros sobrescritos, importaciones parciales ni errores inesperados. PostgreSQL registró 0 deadlocks.
- **Ajuste de un test:** en la primera ejecución falló uno que esperaba un rechazo. Los feriados nacionales de su rango ya existían, así que aplicar la importación era correcto. Se corrigió el rango y el caso quedó como test aparte. No hubo cambios en el código.

No se probaron por HTTP el `500` ni esta simultaneidad. Tampoco un rango simultáneo con una importación que actualiza la descripción de un feriado ya importado.

## Decisiones tomadas

- **Máximo de 366 días, contando ambas fechas** (confirmado el 01/12/2026): evita que un año mal escrito genere miles de registros. Si cambia, hay que actualizarlo en back y front.
