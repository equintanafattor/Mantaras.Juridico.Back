# Agenda: estados simples (Completar, Posponer, Editar, Cancelar)

Rama `feat/agenda-estados-simples` (desde `main` en `f3d8eb6`). **Sin commit, push ni despliegue todavía.**

Versión 2: incluye los cuatro ajustes aprobados por el usuario (avisos, reglas y cobro, fecha válida y filtro). Front aceptó el contrato v2 antes de implementarlo. La QA integrada de la v2 dio 40/40 en tres corridas (ver [QA integrada](#qa-integrada-con-frontend)).

## Resumen

- En pantalla se ven tres estados: **Pendiente**, **Completada** y **Cancelada**. `Pendiente`, `EnCurso` y `Pospuesta` se muestran como Pendiente (abiertas).
- El backend conserva los cinco estados y sus registros históricos. No hay migración de datos ni de esquema.
- **Nuevo, `POST /api/agenda/{id}/posponer`:** en una sola operación cambia la fecha, deja la entrada en `Pendiente` y mueve sus avisos no vistos.
- **Nuevo, `GET /api/agenda/{id}/posponer/vista-previa?fecha=`:** muestra cómo quedaría la entrada y cuántos avisos se mueven, sin guardar nada.
- **Nuevo campo aditivo `puedePosponer`** en el detalle y el listado de Agenda. Es `false` en las entradas de regla y de cobro.
- **Sin cambios:**
  - `transicionesPermitidas` y los estados y acciones de los avisos.
  - Los cálculos de vencida, atrasada y próxima, los filtros y los contadores.
  - `Agenda__PermitirSinFecha`.
  - Editar: sigue sin mover avisos.

## Acciones

| Acción | Llamada | Cuándo se ofrece |
|---|---|---|
| Completar | `PATCH /api/agenda/{id}/estado` `{"estado":"Completada"}` | `transicionesPermitidas` incluye `Completada`: desde Pendiente, EnCurso y Pospuesta, sin pasar por EnCurso. Incluye reglas y cobro. |
| Posponer | Vista previa y luego `POST /api/agenda/{id}/posponer` | Solo si `puedePosponer === true`. Si el campo no viene, la API es anterior y la acción no se ofrece. |
| Editar | `PUT /api/agenda/{id}` | Sin cambios. Mantiene sus validaciones, incluida la que impide quitar el vencimiento a las entradas de regla, y no mueve avisos. |
| Cancelar | `PATCH /api/agenda/{id}/estado` `{"estado":"Cancelada"}` | `transicionesPermitidas` incluye `Cancelada`. |

Reabrir una entrada cerrada sigue siendo `PATCH /estado` con `Pendiente`, según `transicionesPermitidas`. Posponer **no reabre**.

### Restricciones por tipo de entrada

| Entrada | Completar / Cancelar | Posponer | Editar |
|---|---|---|---|
| Manual (Tarea, Cita, Vencimiento, sin clase) | Sí | Sí, si está abierta | Sí |
| Sin fecha | Sí | Sí, si está abierta: recibe la fecha | Sí |
| Generada por una regla | Sí | **No** (`PosponerGeneradaPorRegla`) | Sí, sin poder quitar el vencimiento |
| Seguimiento de cobro | Sí | **No** (`PosponerSeguimientoCobro`) | Sí, sin poder quitar el vencimiento |
| Seguimiento retirado de cobro | No (`transicionesPermitidas: []`) | **No** (`SeguimientoRetiradoDeCobro`) | Sí, sin poder reabrir |

«Generada por una regla» quiere decir que la entrada tiene registro en `AgendaGeneracionesReglas`. Es el mismo criterio que protege el vencimiento al editar. Es «de cobro» si, además, esa generación pertenece a un envío de cobro (`EnviosCobroExpedientes`), retirado o no.

## Contrato final de Posponer

### Vista previa

```
GET /api/agenda/{entradaAgendaId}/posponer/vista-previa?fecha=2026-12-20
```

`200`:

```json
{
  "fecha": "2026-12-20",
  "campo": "FechaInicio",
  "fechaInicio": "2026-12-20",
  "fechaFin": null,
  "fechaVencimiento": null,
  "avisosAMover": 2,
  "avisosACrear": 0,
  "avisosEnElPasado": 1,
  "avisosVistosSinCambios": 1
}
```

- `campo`: `"FechaVencimiento"`, `"FechaInicio"` o `"SinFecha"`. Es la fecha que pasa a ser `fecha`.
- `fechaInicio`, `fechaFin` y `fechaVencimiento`: cómo quedaría la entrada.
- `avisosAMover`: avisos activos no vistos que se desplazan.
- `avisosACrear`: avisos predeterminados de la categoría que se crean. Solo si la entrada no tenía fecha.
- `avisosEnElPasado`: de los movidos y los creados, cuántos quedan con `fechaProgramadaUtc` anterior o igual a ahora. Es una **advertencia: no bloquea el POST**.
- `avisosVistosSinCambios`: avisos activos ya vistos. No cambian.

Valida exactamente lo mismo que el POST y devuelve los mismos errores. No guarda nada y no bloquea la entrada.

### Posponer

```
POST /api/agenda/{entradaAgendaId}/posponer
{ "fecha": "2026-12-20" }
```

- **200:** `EntradaAgendaResponse`, el mismo cuerpo que `GET /api/agenda/{id}`, ya actualizado.
- **Estado resultante:** siempre `Pendiente`, nunca `Pospuesta`. Desde `EnCurso` o `Pospuesta` usa la transición existente a `Pendiente`.
- **Una sola operación:** fecha, estado, avisos y auditoría se guardan en una transacción, con la entrada bloqueada como en el cambio de estado y en el retiro de cobro. Si algo falla, no se guarda nada.
  - Auditoría de la entrada y de cada aviso movido: `fechaModificacion` y `usuarioModificacion`.
- **Fecha válida:**
  - No puede ser anterior a hoy en Argentina (`America/Argentina/Buenos_Aires`).
  - Tiene que ser estrictamente posterior a la fecha actual del campo que se mueve.
  - Si la entrada no tenía fecha, solo aplica la primera condición.
- **Repetir** con la misma fecha devuelve `400 PosponerFechaNoPosterior`. Para reintentar después de un timeout, recargar la entrada.
- **Sin hora:** las horas se conservan. Para cambiarlas se usa Editar.

### Errores

Se evalúan en este orden y se devuelve el primero. Son iguales en el POST y en la vista previa.

| HTTP | Código | Cuándo |
|---|---|---|
| 400 | validación en `Fecha` («La nueva fecha es obligatoria.») | Falta la fecha. Una fecha mal formada da 400 de conversión. |
| 404 | `Agenda.NoEncontrada` | La entrada no existe. |
| 400 | `Agenda.SeguimientoRetiradoDeCobro` | Es el seguimiento de un judicial retirado de cobro. |
| 400 | `Agenda.PosponerSeguimientoCobro` | Es un seguimiento de cobro. |
| 400 | `Agenda.PosponerGeneradaPorRegla` | Fue generada por una regla. |
| 400 | `Agenda.PosponerEntradaCerrada` | Está Completada o Cancelada. |
| 400 | `Agenda.PosponerFechaPasada` | `fecha` es anterior a hoy en Argentina. |
| 400 | `Agenda.PosponerFechaNoPosterior` | `fecha` no es posterior a la fecha que se cambia. |
| 400 | `Agenda.PosponerFechaFueraDeRango` | Al desplazar las otras fechas o los avisos, alguno queda fuera del rango admitido. |
| 400 | `Agenda.PosponerPosteriorAlVencimiento` | Al mover el inicio, el vencimiento quedaría antes. Se resuelve con Editar. |
| 400 | `Agenda.RecordatorioDuplicado` | Un aviso movido coincidiría con la fecha y hora de un aviso ya visto. Es la misma regla que al reprogramar. |

Formato: `ApiErrorResponse` (`errors[].code`, `errors[].message`), igual que el resto de Agenda.

## Qué fecha se mueve

| Entrada | `campo` | Fecha que pasa a ser `fecha` | Otras fechas |
|---|---|---|---|
| Con `fechaVencimiento` y `clase` `Vencimiento` o `null` | `FechaVencimiento` | `fechaVencimiento` | `fechaInicio` y `fechaFin` se desplazan los mismos días. Se conservan la anticipación y la duración. |
| `Tarea`, `Cita`, o `Vencimiento` sin `fechaVencimiento` | `FechaInicio` | `fechaInicio` | `fechaFin` se desplaza igual y se conserva la duración de los eventos de varios días. `fechaVencimiento` **no se mueve**. |
| Sin fecha (`fechaInicio: null`) | `SinFecha` | `fechaInicio`, sin hora | No hay otras. |

- Las horas (`horaInicio`, `horaFin`, `horaVencimiento`) no cambian.
- Nunca se crea un vencimiento.
- En una serie, solo cambia esta ocurrencia, igual que al editar.

## Avisos

- **No vistos** (activos con `atendido = false`): se desplazan la misma cantidad de días que el campo que se mueve.
  - Se conservan la hora local de Argentina, el origen (`Manual`, `Categoria`, `Regla`) y el id.
  - Puede quedar alguno en el pasado: la vista previa lo cuenta en `avisosEnElPasado` y el POST lo acepta.
- **Vistos** (`atendido = true`) y **dados de baja** (`activo = false`): no cambian.
- **Entrada sin fecha:** no hay avisos que mover. Se crean los avisos predeterminados activos de su categoría, igual que cuando Editar le asigna la primera fecha. Sin hora, se calculan desde las 9:00 locales.
- **Editar no cambia:** un `PUT` que modifica fechas sigue sin mover avisos.
- No cambia nada en los estados ni en las acciones de los avisos.

## Reglas y seguimiento de cobro

- No se pueden posponer, ni desde la interfaz (`puedePosponer: false`) ni desde la API (400).
- Se pueden completar, cancelar y editar como hasta ahora. Editar mantiene la protección del vencimiento.
- **No se recalcula la regla ni el plazo de 120 días hábiles.** La generación y el envío de cobro no cambian.
- **Seguimiento retirado de cobro:** `puedePosponer: false`, `transicionesPermitidas: []` y el bloqueo de reapertura sigue vigente.

## Filtro «Pendiente» (front)

- El filtro «Pendiente» usa `GET /api/agenda?soloAbiertas=true`, sin `estado`. Incluye Pendiente, EnCurso y Pospuesta.
- `soloAbiertas` se combina con búsqueda, categoría, responsable, fichas, `desde`/`hasta` y orden, antes de contar y paginar.
- «Estados anteriores» sale del filtro habitual. El historial se conserva: los registros siguen con su estado y `estado=EnCurso` o `estado=Pospuesta` siguen aceptándose.
- No requiere cambios en el backend.

## Compatibilidad

- **Contratos actuales:** no cambian. `puedePosponer` y la vista previa son agregados.
- **Cambio de comportamiento solo en Posponer**, que no se publicó: ahora mueve avisos, rechaza reglas y cobro, y rechaza fechas no válidas.
- **Estados históricos:** las entradas `EnCurso` y `Pospuesta` siguen guardadas así. Se pueden completar, cancelar o posponer directamente, y al posponerlas quedan en `Pendiente`.
- **`PATCH /estado` a `EnCurso` o `Pospuesta`:** sigue aceptándose. Front no lo ofrece.
- **Rollback:** volver a la API anterior no afecta los datos, porque no hay migración. Sin `puedePosponer`, front oculta la acción.

## Resultados de pruebas

Pruebas automáticas con servicios, transacciones y bloqueos reales, contra la base aislada `mantaras_juridico_test_estados` (PostgreSQL 18 local). La base de desarrollo no se usó.

**Pruebas de Posponer:** 20, en [`tests/Mantaras.Juridico.Tests/Agenda/PosponerAgendaTests.cs`](../tests/Mantaras.Juridico.Tests/Agenda/PosponerAgendaTests.cs). Cubren:

- **Completar y posponer**
  - Completar directo desde Pendiente, EnCurso y Pospuesta (estos dos, guardados como históricos).
  - Posponer desde los tres estados abiertos: fecha, hora, estado `Pendiente`, auditoría y aviso movido con id, origen y usuario.
- **Fechas**
  - Evento de varios días: duración y horas.
  - Vencimiento manual, y entrada sin clase con vencimiento.
  - Tarea con fecha límite: no la mueve y rechaza pasarla.
  - Tarea sin fecha: recibe la fecha y los avisos de su categoría.
  - Fecha válida: anterior a hoy, igual o anterior a la actual, comparada con la fecha límite en los vencimientos, y en entradas sin fecha.
- **Avisos**
  - Manual y de categoría no vistos, movidos con hora local y origen. Uno visto y uno dado de baja, intactos.
  - Vista previa que coincide y no guarda nada.
  - Vista previa sin fecha, con avisos a crear.
  - Choque con un aviso visto: `RecordatorioDuplicado`, sin cambios.
  - Editar sigue sin mover avisos.
- **Reglas y cobro**
  - Entrada de regla rechazada: entrada, avisos y generación intactos. Se puede completar.
  - Seguimiento de cobro con y sin vencimiento rechazado: entrada, avisos, envío, generación y fecha de seguimiento intactos.
  - Retirado: no se pospone ni se reabre.
- **Rechazos y atomicidad**
  - Entradas cerradas rechazadas.
  - Entrada inexistente, y fecha fuera de rango sin cambios.
  - Falla al confirmar: no quedan ni la fecha, ni el estado, ni los avisos. Luego se puede posponer normalmente.
  - Repetir con la misma fecha: `PosponerFechaNoPosterior`, sin cambios.
- **Listado, filtros y panel**
  - Filtros `soloAbiertas` y `hasta`.
  - Panel: −1 vencido, +1 próximo, hoy y atrasados igual.

**Regresión:** suite completa de 209 pruebas (Agenda, avisos, reglas, cobro y retiro, panel, días inhábiles, juzgados, expedientes). 209/209 en tres corridas seguidas, sin pruebas omitidas.

**HTTP contra la API en `http://localhost:5099`, con la misma base aislada:**

- **Vista previa:**
  - `200`, con `campo` como texto y los conteos.
  - Sin `fecha`: 400 en `Fecha`.
  - Fecha pasada: `PosponerFechaPasada`.
- **POST:**
  - Deja la entrada en `Pendiente`.
  - El aviso manual se movió a las 9:00 de Argentina (`12:00Z`), con su origen.
  - Repetir con la misma fecha: `PosponerFechaNoPosterior`.
- **Listado:** ningún seguimiento de cobro con `puedePosponer: true`.

## QA integrada con frontend

**v2: 40/40 en tres corridas seguidas**, cada una con datos nuevos.

- **Dispositivos:** escritorio (1440×900) y celular táctil emulado (390×844).
- **Código:** este working tree sin commit, copiado a una carpeta temporal: `f3d8eb6` más 15 archivos modificados o nuevos. La huella son los primeros 12 caracteres del sha256 de `git diff` más el contenido de los archivos sin seguimiento, ordenados: `142c87b1afab`.
- **Entorno:** API en Production en `:5099`, con `--no-launch-profile`, contra la base nueva y aislada `mantaras_estados_v2_test_qa` (PostgreSQL 18, solo loopback). En `api-v2.log` no hubo ninguna línea `fail:`.

Lo confirmado contra la API:

1. **Vista previa:**
   - El diálogo muestra «Se mueve 1 aviso sin ver 7 días» y «El aviso ya visto no cambia».
   - En otra entrada, `avisosEnElPasado = 1` aparece como advertencia y no bloquea.
2. **`POST /posponer`:**
   - Es la única llamada que modifica datos.
   - Deja la entrada en `Pendiente`, mueve el vencimiento y corre el inicio.
   - El aviso no visto avanza exactamente 7 × 24 h y conserva su origen.
   - El aviso visto no cambia y sigue con `atendido = true`.
3. **Fechas no válidas:** front bloquea la misma fecha y las anteriores a hoy antes de enviar. La API también las rechaza; está cubierto por las pruebas del backend.
4. **Seguimiento de cobro:** `puedePosponer: false`, y el POST responde `400 Agenda.PosponerSeguimientoCobro`.
5. **Entrada de regla:** `puedePosponer: false`, y el POST y la vista previa responden `400 Agenda.PosponerGeneradaPorRegla`.
6. **Filtro Pendiente:** pide `soloAbiertas=true` sin `estado`. Incluye EnCurso y Pospuesta y excluye las cerradas.
7. **Seguimiento retirado:** no se ofrece Reabrir ni Posponer.

No se reprodujo en el navegador: `RecordatorioDuplicado`. Lo cubren las pruebas del backend.

Informe del front, en el repo `Mantaras.Juridico.Front`: `docs/qa/agenda-estados-simples/README.md` y `docs/brief-backend-agenda-estados-simples.md`.

**v1 (histórico, reemplazado por la v2):** 36/36, en escritorio (1440×900) y celular emulado (390×844). Usó el working tree sin commit, en Production en `:5099`, con la base aislada `mantaras_estados_test_qa`. El informe está en el repo del front: `docs/qa/agenda-estados-simples/README.md`. De la v1 dejaron de valer dos cosas:

- Los avisos ya no quedan con su fecha.
- Las entradas de regla y de cobro ya no se pueden posponer.

## Decisiones tomadas

Las cuatro fueron aprobadas por el usuario el 2026-12-04:

1. Posponer mueve los avisos no vistos; los vistos quedan intactos. Editar no cambia. Todo se guarda en una sola operación.
2. No se puede posponer en seguimientos de cobro ni en entradas generadas por reglas, ni desde la interfaz ni desde la API.
3. La fecha nueva tiene que ser posterior a la que se cambia y no anterior a hoy en Argentina.
4. El filtro Pendiente usa `soloAbiertas=true`. «Estados anteriores» sale del filtro habitual y el historial se conserva.

Para completar estas decisiones definí lo siguiente, coordinado con front:

- El choque de un aviso movido con uno visto se rechaza con `RecordatorioDuplicado`, la misma regla que al reprogramar.
- La advertencia de avisos en el pasado no bloquea el POST.
