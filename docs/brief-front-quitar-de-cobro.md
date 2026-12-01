# Brief front: quitar de cobro

Estado back: integrado en `main` (rama `feat/quitar-de-cobro`). Los retiros se probaron solo en bases aisladas, no con datos reales.
Incluye la migración `AgregarRetiroCobro`, que se aplica al iniciar la API. Requiere sesión, con los mismos permisos que editar el judicial (`PUT /api/expedientes/{id}`).

## Qué hace

Retira un judicial del seguimiento de cobro. El judicial, el envío y su historial se conservan. Queda registrado quién lo retiró y cuándo.

**Retirado no significa cobrado.** Conviene mostrar "Retirado de cobro", y no "Cobrado" ni "Finalizado".

Esta entrega no permite restaurar el seguimiento, reenviar ni eliminar el envío. Conviene pedir confirmación antes de retirar.

## Acción

```
PATCH /api/expedientes/{expedienteId}/quitar-de-cobro
```

No lleva body. Responde `200` con el `EnvioCobroResponse` completo y actualizado. Es el mismo objeto que `envioCobro` en el detalle y los listados, así que se puede reemplazar directamente.

| Situación | Respuesta |
|---|---|
| Entrada de Agenda abierta (`Pendiente`, `EnCurso` o `Pospuesta`) | `200`. Registra el retiro y la entrada pasa a `Cancelada`. |
| Entrada `Completada` o `Cancelada` | `200`. Registra el retiro y la entrada no cambia. |
| Ya estaba retirado (reintento, doble clic u otro usuario) | `200` con la fecha y el usuario del **primer** retiro. No cambia nada. |
| El judicial no tiene envío de cobro | `400` `Expedientes.EnvioCobroNoRegistrado` |
| El judicial no existe | `404` `Expedientes.NoEncontrado` |
| Sin sesión | `401` |

- Los errores `400` y `404` de la tabla usan el formato de siempre: `{ "errors": [{ "code": "...", "message": "..." }] }`.
- También se puede retirar un judicial dado de baja.
- El retiro y la cancelación se guardan juntos: si algo falla, no se guarda ninguno de los dos.

## Campos nuevos en `envioCobro`

| Campo | Tipo | Descripción |
|---|---|---|
| `retirado` | `boolean` | `true` si se retiró del seguimiento. |
| `fechaRetiro` | `string \| null` | Fecha y hora en UTC (ISO 8601, termina en `Z`). Hay que convertirla a hora de Argentina para mostrarla. |
| `usuarioRetiro` | `string \| null` | Quién lo retiró, con el mismo formato que `usuarioRegistro`. |

Si no está retirado, los valores son `false`, `null` y `null`. Los demás campos no cambian.

```json
"envioCobro": {
  "envioCobroExpedienteId": 98,
  "tipoDocumento": "Cedula",
  "fechaEnvio": "2025-12-01",
  "agendaGeneracionReglaId": 123,
  "reglaVencimientoId": 1,
  "entradaAgendaId": 183,
  "fechaVencimiento": "2026-05-18",
  "fechaSeguimiento": "2026-05-18",
  "estadoSeguimiento": "Cancelada",
  "diasParaSeguimiento": -197,
  "seguimientoVencido": false,
  "advertencias": [],
  "fechaRegistro": "2026-12-01T21:33:12.659769Z",
  "usuarioRegistro": "Ana Pérez",
  "retirado": true,
  "fechaRetiro": "2026-12-01T21:33:13.354801Z",
  "usuarioRetiro": "Ana Pérez"
}
```

Los campos aparecen en:

- **Listado de cobro:** `GET /api/expedientes/cobro`.
- **Detalle judicial:** `GET /api/expedientes/{id}`.
- **Listado general y edición:** `GET /api/expedientes` y la respuesta de `PUT /api/expedientes/{id}`.

En el detalle y el listado general, `envioCobro` sigue siendo `null` si el judicial nunca tuvo un envío.

Para saber si está retirado hay que usar **`retirado`**, no `estadoSeguimiento`. Una entrada se puede cancelar desde Agenda sin retirar el judicial, y un judicial retirado puede tener la entrada `Completada`.

El botón "Quitar de cobro" va solo si `envioCobro !== null && !envioCobro.retirado`. Si está retirado, no hay que mostrar `diasParaSeguimiento` como un plazo en curso: se sigue calculando y puede ser negativo.

## Filtro "Incluir retirados"

`GET /api/expedientes/cobro` acepta un parámetro nuevo:

| Param | Tipo | Default | Descripción |
|---|---|---|---|
| `incluirRetirados` | `boolean` | `false` | `false`: excluye los retirados. `true`: los **suma** a los demás; no devuelve solo los retirados. |

```
GET /api/expedientes/cobro?incluirRetirados=true&busqueda=perez&seguimientoVencido=false&page=1&pageSize=20
```

- **Combinación:** funciona junto con `busqueda`, `soloActivos` y `seguimientoVencido`. Un resultado tiene que cumplir todos los filtros.
- **Totales:** se aplica antes de contar y paginar, así que `totalItems`, `totalPages` y `hasNextPage` ya lo tienen en cuenta. Al cambiarlo, hay que volver a la página 1.
- **Vencidos:** una entrada cerrada no está vencida. Por eso, con `seguimientoVencido=true` no aparecen retirados, aunque se use `incluirRetirados=true`. Con `false` u omitido, sí.
- **Judiciales dados de baja:** para ver los que además están retirados hacen falta `soloActivos=false` e `incluirRetirados=true`.
- **Orden:** no cambia (por `fechaSeguimiento`).
- **Valor inválido** (`incluirRetirados=abc`): `400` con formato `ValidationProblemDetails`.

## Editar un judicial retirado

Guardar cambios con `PUT` **no** reactiva el seguimiento ni crea otro:

- **`envioCobro` omitido, `null` o con los mismos datos:** `200`, sigue retirado.
- **`envioCobro` con otro documento u otra fecha:** `400` `Expedientes.EnvioCobroYaRegistrado`. No se guarda ningún cambio del judicial, igual que hoy.

Dar de baja y restaurar el judicial tampoco reactiva el seguimiento.

## Agenda, avisos y panel

Si la entrada estaba abierta, al cancelarla deja de aparecer en:

- **Pendientes:** `GET /api/agenda?soloAbiertas=true`.
- **Avisos sin atender:** `GET /api/recordatorios-agenda?estado=Vencido&soloEntradasAbiertas=true`. Hay que mandar **`soloEntradasAbiertas=true`**: el default es `false`, y así se siguen listando los avisos de entradas cerradas. Los avisos se conservan y no se marcan como atendidos.
- **Panel:** la entrada no suma en las cifras de Agenda ni aparece en los próximos elementos.

Después del `200`, hay que volver a consultar el listado de cobro, el detalle judicial, Agenda, los avisos y el panel. Si el retirado era el único de la última página, hay que volver a la anterior.

## No se puede reabrir un seguimiento retirado

Si el judicial está retirado de cobro, su entrada de Agenda no puede volver a `Pendiente`, `EnCurso` ni `Pospuesta`. Esto vale tanto si el retiro canceló la entrada como si ya estaba `Completada` o `Cancelada`. La API lo valida siempre, incluso si la solicitud no viene del front.

`PATCH /api/agenda/{entradaAgendaId}/estado` responde `400` y no guarda ningún cambio:

```json
{ "errors": [{
  "code": "Agenda.SeguimientoRetiradoDeCobro",
  "message": "No se puede reabrir este seguimiento porque el expediente fue retirado de cobro."
}] }
```

- **Botón de reabrir:** hay que usar `transicionesPermitidas`. En estas entradas es `[]`, tanto en `GET /api/agenda` como en `GET /api/agenda/{id}`. No hay campos nuevos en Agenda. El front no debe deducir las transiciones a partir de `estado`.
- **Si llega el error** (por ejemplo, porque otro usuario retiró el judicial con la pantalla abierta): mostrar `message` y volver a consultar la entrada, Agenda, los avisos, el panel y el judicial. Conviene identificarlo por `code`, no por el texto.
- **Historial:** se sigue consultando como antes. La entrada, sus avisos, el envío y los datos del retiro no se ocultan. Para ver la entrada en el listado de Agenda no hay que mandar `soloAbiertas=true`, y para ver sus avisos no hay que mandar `soloEntradasAbiertas=true`.
- **Mismo estado:** enviar el estado que la entrada ya tiene sigue devolviendo `200` sin cambios.
- **Demás entradas:** no cambian. Un seguimiento `Completado` o `Cancelado` **sin retirar** se puede reabrir como siempre.

**Solicitudes simultáneas.** La API procesa los cambios de estado y el retiro de una misma entrada de a uno:

| Qué se procesa primero | Resultado |
|---|---|
| Retiro y después reapertura | La reapertura devuelve `400` `Agenda.SeguimientoRetiradoDeCobro`. |
| Reapertura y después retiro | Las dos devuelven `200`. El judicial queda retirado y la entrada, `Cancelada`. |
| Se completa y después se retira | Las dos devuelven `200`. El judicial queda retirado y la entrada, `Completada`. |
| El retiro cancela la entrada y después se la quiere completar | Completarla devuelve `400` `Agenda.TransicionEstadoInvalida`. |

En ningún orden queda abierta la entrada de un judicial retirado. La respuesta de una reapertura puede quedar desactualizada si el retiro se procesa enseguida; al volver a consultar se ve el estado final.

## Datos existentes

- La migración agrega `FechaRetiro` y `UsuarioRetiro` al envío. Los envíos actuales quedan como no retirados, y los demás datos no cambian.
- El envío retirado sigue activo. Así se conserva el historial y volver a guardar el judicial no genera otro seguimiento.
- La base exige que la fecha y el usuario del retiro estén los dos completos o los dos vacíos.
- Si ya hay retiros, revertir la migración falla para no borrar esos datos.

## QA local

La URL y el acceso se pasan por el canal local, no en este documento. La API acepta solicitudes del front en `http://localhost:3000`. Los casos de prueba se encuentran buscando `QA COBRO`: hay 4 sin retirar y 2 retirados.

## Verificado (base aislada)

- **Build:** 0 errores y 0 advertencias. **Suite completa:** 137/137, sin omitidos; 16 tests son de esta entrega.
- **Retiro:** los tres estados abiertos, completado y cancelado, incluida la auditoría. También se probó repetirlo.
- **Reapertura:** los tres estados abiertos rechazados sin cambiar datos, el historial disponible, `transicionesPermitidas` vacío y los seguimientos sin retirar, que se pueden reabrir.
- **Concurrencia:** 10 rondas de 8 retiros simultáneos, el cruce con otros cambios de estado, retiro y reapertura en los dos órdenes, y 30 rondas sin pausas con 2 retiros y 3 reaperturas a la vez.
- **Rollback:** con un error al guardar el envío y con un error al confirmar la transacción.
- **Listado y edición:** filtros combinados, totales, paginación y guardar de nuevo sin reactivar.
- **Agenda:** Pendientes, avisos y panel.
- **Migración:** aplicada sobre 3 envíos cargados con el esquema anterior. Los hashes de los datos previos de envíos, entradas y judiciales no cambiaron. Se probó `Down` y `Up`, y que `Down` falle si hay retiros.
- **HTTP contra la API real:** 18/18 en la primera versión, más 22/22 con la validación de reapertura.

El front también lo probó contra la API real con una base aislada: 20/20 verificaciones, en escritorio y celular. No se hicieron retiros de prueba en producción.
