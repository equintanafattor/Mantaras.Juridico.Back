# Movimiento con seguimiento de Agenda

Contrato contrastado con la rama local `feat/movimiento-con-seguimiento` de Front, en particular con `HistorialObservaciones`, `useSeguimiento`, los tipos de observaciones y el detalle de Agenda. La integración local por HTTP quedó verificada en el cierre de QA. Actualizar primero la API. Una versión anterior podría ignorar el objeto adicional y crear sólo el movimiento.

## Rutas y permisos

Usar el mismo token Bearer que en el alta de movimientos y Agenda. Aplica la política global de usuario autenticado. Para el seguimiento se exige un destino activo y una categoría activa de `GET /api/agenda/opciones` (`tiposEntrada[].id`). La clase de la entrada siempre es Tarea. El frontend puede sugerir la categoría para tareas.

| Destino | POST de vista previa (200) | POST de alta (201) |
| --- | --- | --- |
| Administrativo | `/api/casos/{id}/observaciones/seguimiento/vista-previa` | `/api/casos/{id}/observaciones` |
| Judicial | `/api/expedientes/{id}/observaciones/seguimiento/vista-previa` | `/api/expedientes/{id}/observaciones` |

Sin seguimiento, omitir `seguimiento` o enviar null. Se mantiene el alta habitual, por ejemplo `{"texto":"Se recibió la constancia","fechaMovimiento":"2026-12-15"}`. El texto del alta es obligatorio y admite hasta 2000 caracteres. La fecha de movimiento omitida toma el día actual de Buenos Aires. La auditoría registra la hora real de creación y el usuario. No hay edición ni seguimiento en observaciones de cliente.

## Vista previa y confirmación

La vista previa admite el mismo cuerpo que el alta. Puede omitirse el texto, la clave y la fecha confirmada. No escribe ni reserva la clave. Enviar fechas civiles ISO sin hora. Sugerir la fecha de movimiento como base editable y enviarla explícitamente al contar días hábiles.

```json
{
  "texto": "Se recibió el informe",
  "fechaMovimiento": "2026-12-15",
  "seguimiento": {
    "tipoEntradaAgendaId": 3,
    "titulo": "Revisar el informe",
    "fechaBase": "2026-12-18",
    "diasHabiles": 2,
    "aviso": { "baseCalculo": "Vencimiento", "minutosAnticipacion": 60 }
  }
}
```

Ejemplo de respuesta con calendario cubierto, sin inhábiles adicionales y un aviso automático distinto del manual, al 17/12/2026.

```json
{
  "entradaAgendaId": null,
  "fechaCalculada": "2026-12-22",
  "avisosAutomaticos": 1,
  "avisoManualCreado": true,
  "advertencias": [],
  "advertenciasFechas": ["MovimientoRetroactivo"]
}
```

Mostrar la fecha y advertencias. Para guardar, agregar dentro de `seguimiento` el UUID `claveIdempotencia` y `fechaConfirmada` igual a la fecha que aceptó el usuario. Invalidar la vista al cambiar los datos. El servidor vuelve a calcular. Sólo el alta exitosa consume la clave. Ante un corte de conexión repetir el cuerpo completo con la misma clave. Para otra operación generar otro UUID.

Ejemplo de alta con fecha exacta en sábado.

```json
{
  "texto": "Se agregó documentación",
  "fechaMovimiento": "2026-12-16",
  "seguimiento": {
    "tipoEntradaAgendaId": 3,
    "titulo": "Verificar documentación",
    "fechaExacta": "2026-12-19",
    "fechaConfirmada": "2026-12-19",
    "claveIdempotencia": "4e845d89-ad22-42fa-8530-91617ec120f8"
  }
}
```

El 201 devuelve la observación habitual con `seguimiento` del mismo formato que la vista previa, ahora con `entradaAgendaId`. El reintento devuelve los mismos identificadores y el resumen original. Refrescar historial, Agenda y panel. El detalle de Agenda expone `observacionOrigenId`, `fechaBaseMovimiento` y `diasHabilesMovimiento` (estos dos últimos son null para fecha exacta).

## Fechas y avisos

- Título obligatorio de hasta 300 caracteres. Elegir exactamente una modalidad. La fecha exacta se conserva incluso en fin de semana, feria o feriado.
- Para 1 a 36500 días hábiles se usa el motor de reglas de Agenda en sentido posterior. Se excluye la base y se empieza al día siguiente. Se omiten sábados, domingos y fechas inhábiles activas. Desde el viernes 18/12/2026, dos hábiles terminan el martes 22 si lunes y martes son hábiles. Con el lunes inhábil activo terminan el miércoles 23. Con el lunes desactivado vuelven al martes.
- Desde el jueves 31/12/2020, con el 1 y el 4 de enero inhábiles, el primer hábil es el 05/01/2021. Se revisan ambos años. Cada año sin calendario importado agrega a `advertencias` un objeto con `codigo`, `mensaje` y `anio`. La falta de cobertura permite confirmar.
- `advertenciasFechas` puede contener `MovimientoRetroactivo`, `BaseRetroactiva` y `SeguimientoVencido`. Se permiten fechas pasadas. La tarea queda Pendiente, con inicio y vencimiento iguales a la fecha confirmada y sin hora. Cambios posteriores del calendario no recalculan la entrada.
- `aviso` es opcional. Acepta `Inicio` o `Vencimiento` y entre 0 y 525600 minutos de anticipación. Se usa la hora habitual de las 09:00 de Buenos Aires. Primero se generan los avisos activos de categoría. Si el manual coincide en fecha y hora, queda el de categoría y `avisoManualCreado` es false. No hacer un segundo POST de avisos.

## Errores

En un 409 por cambio de fecha mostrar la nueva vista, pedir confirmación de nuevo y sólo entonces reenviar con la nueva `fechaConfirmada`. No se guardó ninguna parte de la operación.

```json
{
  "errors": [{"code":"Seguimiento.FechaCambiada","message":"Cambió la fecha calculada. Confirmá la nueva fecha."}],
  "vistaPrevia": {
    "entradaAgendaId": null, "fechaCalculada": "2026-12-23",
    "avisosAutomaticos": 1, "avisoManualCreado": true,
    "advertencias": [], "advertenciasFechas": ["MovimientoRetroactivo"]
  }
}
```

| HTTP | Tratamiento |
| --- | --- |
| 400 | `Seguimiento.Invalido`, `Seguimiento.ConfirmacionRequerida` u `Observacion.SeguimientoNoCorresponde`. También rige la validación habitual del modelo. |
| 401 | Requiere autenticación. |
| 404 | El destino del alta no existe. |
| 409 | `Seguimiento.ClaveReutilizada` indica que la clave ya se guardó con otros datos. Revisar el historial antes de crear una operación distinta. |

## Migración y verificación

La API aplica `20261217211948_SeguimientoMovimiento` al iniciar. Agrega columnas opcionales para clave UUID única, huella y resumen del alta en Observaciones, y origen único con FK restrictiva, base y cantidad en EntradasAgenda. EF guarda el grafo completo en una única transacción. Se mantienen las reglas de cobro y `Agenda__PermitirSinFecha`. El seguimiento no crea una generación de regla.

Verificación del 17/12/2026 en PostgreSQL 16 temporal, base nueva `mov_test_17_final`. Compilación sin errores ni advertencias. EF confirmó que el modelo coincide con la migración. La herramienta de EF informó las advertencias existentes sobre los valores predeterminados de OrigenDiaInhabil y TipoExpediente.

La suite completa de `dotnet test --no-restore` pasó 213 pruebas, sin fallos ni omisiones. Las cuatro pruebas nuevas de servicios y repositorios cubren alta simple, ambos destinos, fecha exacta en sábado, retroactividad, cobertura y cambio de calendario, cruce de año, feria, feriados activos e inactivos, trazabilidad, avisos y deduplicación, inactividad, reintentos concurrentes, conflicto de contenido y rollback por una restricción de prueba en RecordatoriosAgenda. Los recorridos de navegador y las verificaciones posteriores se detallan a continuación.

## Cierre de QA integrada · 17/12/2026

**Integración local verificada.** Chrome usó la API real en `127.0.0.1:5179` con PostgreSQL 16 temporal. El registro `%TEMP%/mov-seg-qa/out.log` identifica el directorio `api` y la aplicación de `20261217211948_SeguimientoMovimiento` antes de escuchar en ese puerto. Las cuatro DLL de ese directorio coinciden byte por byte por SHA-256 con la recompilación actual de Back mediante `dotnet build --no-restore --no-incremental` (Debug, net8.0). Infrastructure incluye la migración. No se repitieron los recorridos de Chrome.

**Pendiente de validación manual** — teclado nativo en celular físico. Chrome táctil emulado a 390 × 844 y el alto reducido a 415 px sólo verifican el espacio disponible.

### Cobertura y resultados

Todos los casos de esta matriz pasaron. Los pares son IDs de movimiento / entrada de Agenda en escritorio y luego en móvil emulado. Evidencia de Front en `docs/qa/movimiento-con-seguimiento/` con `qa.mjs`, `resultados.json` y capturas. Las consultas HTTP las hizo el script de Chrome contra la misma API. Las pruebas de Back ejercitaron servicios y repositorios sobre PostgreSQL aislado.

| Caso | Medio | Evidencia |
| --- | --- | --- |
| Fecha exacta | Chrome y HTTP, ambos tamaños | Domingo 06/01/2030 sin desplazamiento. Administrativo 14/11 y 21/17. Judicial 15/12 y 22/18. |
| Hábiles administrativos y calendario incompleto | Chrome, HTTP y Back | Base editada, movimiento retroactivo, feria, cruce de año y advertencia de cobertura. 16/13 y 23/19. |
| Cambio tras vista previa | Chrome, HTTP y Back | Nuevo feriado, 409, cancelación sin otro POST y reconfirmación del 04 al 07 de enero de 2041 y 2047. Back comprobó que el rechazo no creó movimiento. |
| Hábiles judiciales | HTTP y Back, prueba nueva `Judicial_Habiles_Consulta_Posterior` | Viernes 04/01/2030 más un hábil dio lunes 07/01. Relectura sin seguimiento de EF tras limpiar el contexto. Expediente correcto, sin Caso adicional, movimiento y fecha originales, Tarea Pendiente, vencimiento, base, cantidad, sin regla y un aviso de cada origen. |
| Avisos y fechas pasadas | Chrome, HTTP y Back | Judicial exacto con manual coincidente conservó un aviso. Vencido 01/02/2020 con confirmación cancelada y luego aceptada, dos avisos distintos en 17/14 y 24/20. |
| Reintento tras perder la respuesta | Chrome y HTTP | Doble clic y respuesta interceptada después de persistir. Mismo cuerpo, mismos IDs y un solo movimiento en historial. 18/15 y 25/21. |
| Tres altas concurrentes | Back, `Reintentos_Concurrentes_Y_Conflicto` | Tres contextos con la misma clave devolvieron un ID. Quedaron un movimiento, una tarea y un aviso. Otro texto dio `Seguimiento.ClaveReutilizada`. |
| Fallo al insertar avisos | Back, `Fallo_De_Aviso_Revierte_Todo` | Restricción temporal `fallo_qa` en RecordatoriosAgenda. Tras el error, cero movimientos y tareas del pedido y conteo de avisos sin cambios. |
| Consulta posterior | Chrome, HTTP y Back | GET del historial del destino, detalle de Agenda y avisos. Se verificaron enlace al movimiento, origen, Tarea Pendiente, vencimiento y horarios únicos. Back verificó además las asociaciones persistidas, la base y los días. |

Cada recorrido de Chrome registró nueve POST de alta, siete movimientos y seis tareas. La suite anterior de Back pasó 213/213. En el cierre se ejecutó el filtro `FullyQualifiedName~SeguimientoMovimientoTests` en la base nueva `mov_test_cierre_17`, con migraciones desde cero. Pasaron 5/5, sin omisiones, incluida la prueba judicial nueva y los conteos reforzados de concurrencia y rollback. La instancia temporal quedó detenida. La suite completa de Front mantiene el fallo previo reproducido en main en `tests/casos-administrativos.test.mjs:14` (132/133).

### Identificación del código y la evidencia

Ambas ramas se llaman `feat/movimiento-con-seguimiento`. Los cambios están sin commit. Los HEAD identifican las bases y las huellas SHA-256 distinguen los artefactos locales.

| Artefacto | Identificador |
| --- | --- |
| Back HEAD | `a8e299c2db36543f85ade156acf4785a8adba61f` |
| Front HEAD | `b847220ea4920b0957fb40b209ab9ca319a3323b` |
| Front, ocho archivos locales de src al cierre | `f486b3009a18076b9c3ba09266f737b96f6a40dfe39ea71e1fe85fb6df6b4b18` |
| Mantaras.Juridico.Api.dll | `281B0448321B8F90AEEC14470ACEB9F51D6203F882151C7574CC37B7C7F054C9` |
| Mantaras.Juridico.Application.dll | `2528A83E4E6B4BADD28245188251300C45040EB506F7EF7DFA02E34D730E93BB` |
| Mantaras.Juridico.Domain.dll | `85485AEB20670E48BE0772202524BB025DEF1756A5093CEAED1CFA5CD8353367` |
| Mantaras.Juridico.Infrastructure.dll | `4A368BFD94561FF8676F82172018E038AF0418CAF4B3BD666E6046F8119A3C4E` |
| 20261217211948_SeguimientoMovimiento.cs | `7473A296FB512E201BDEE83111C1EC1A758446E34250174D924605F4A50E93B4` |
| SeguimientoMovimientoTests.cs al cierre | `D7B9DD687BB06E0A1B2DA3D354965A6B6B7BA0B2DBBFFB8224B6408B247AEB0E` |
| qa.mjs | `B0E15A8A20771898F7E53EE7B3A9883709D073ECD782F9B019266C5A6897B94B` |
| resultados.json | `A44E600187CEA65C09EA4F8C70D599209DFC240CA4CDF52854DBFD324D30F68E` |

La huella de Front toma las rutas ordenadas de `git ls-files -mo --exclude-standard -- src`. Por archivo concatena ruta UTF-8, byte cero, contenido original y byte cero. Es una huella del árbol local al cierre. La comparación binaria contra la compilación usada por Chrome corresponde a Back.

### Complemento por HTTP y SQL en base aislada

| Vía | Resultado |
| --- | --- |
| HTTP y SQL adicionales, base nueva | En judicial se forzó un error al insertar avisos mediante la restricción temporal `fallo_cierre`. HTTP 500 y conteos antes y después de 0 movimientos, 0 entradas y 0 avisos. Retirada la restricción, tres POST simultáneos con la misma clave dieron 201 y los mismos IDs. SQL confirmó 1 movimiento, 1 entrada y 2 avisos. |
| GET posteriores al reintento judicial | Expediente 1, movimiento 2, entrada 2, Tarea Pendiente, base 18/12/2026, dos hábiles, vencimiento 22/12/2026. Aviso de categoría el 21 y manual el 22 a las 09:00 de Buenos Aires. |

Los identificadores de las dos bases son independientes. La evidencia se conserva en Front, en `docs/qa/movimiento-con-seguimiento/`. El recorrido original está en `qa.mjs` y `resultados.json`. El complemento está en `cierre.mjs` y `cierre.json`. Este último requiere una base desechable vacía y migrada, con la API y psql dirigidos al mismo clúster temporal. Modifica una restricción de la tabla de avisos.
