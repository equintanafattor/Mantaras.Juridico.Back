# Brief final de backend: carga simple de Agenda

30/11/2026. Responde al brief de front de `feat/agenda-carga-simple`, que ya integró los puntos 1 a 3 y terminó la regresión.

- **Opción para habilitar tareas sin fecha:** `Agenda:PermitirSinFecha` (variable de entorno `Agenda__PermitirSinFecha`). **Valor predeterminado: `false`.** Se lee al iniciar la API: para cambiarla, hay que reiniciarla.
- **Migración:** una, `20261130134533_AgendaCargaSimple`. Se aplica sola al iniciar la API, aunque la opción esté apagada.
- **Código:** la versión a publicar es `93a77df` más la [corrección](#corrección-vencimiento-de-las-entradas-de-regla), que va en el commit siguiente y **ya validó front**. **No publicar todavía:** faltan el commit del front, la revisión de los datos reales y la autorización (ver [Estado de la rama](#estado-de-la-rama)).
- **Antes de publicar:** leer [Despliegue](#despliegue) y [Volver atrás](#volver-atrás).

| # | Pedido | Estado en back |
|---|---|---|
| 1 | Tareas sin fecha | Implementado, **apagado por defecto** (ver [Despliegue](#despliegue)) |
| 2 | Evitar duplicados al reintentar un alta | Implementado |
| 3 | Guardar el tipo de entrada | Implementado |
| 4 | Elegir los avisos automáticos en el alta | **Fuera de esta entrega:** falta la decisión del estudio (ver [punto 4](#4-elegir-los-avisos-automáticos-en-el-alta-fuera-de-esta-entrega)) |

Incluye la migración `AgendaCargaSimple`. Con la opción del punto 1 apagada, lo que enviaba el front anterior sigue funcionando igual. Las respuestas solo suman campos.

## 1. Tareas sin fecha

### Habilitación

La API acepta `fechaInicio: null` solo con la opción en `true`. El orden está en [Despliegue](#despliegue).

`GET /api/agenda/opciones` siempre informa `permiteSinFecha`, también cuando es `false`. Si no viene, la API es la anterior. El front muestra «Sin fecha» solo cuando es `true`, así que habilitarla no requiere publicarlo de nuevo.

Si se apaga después de usarla, no se pueden crear más entradas sin fecha, pero las existentes se siguen devolviendo con `null`. Para editarlas con `PUT` hay que asignarles una fecha; el cambio de estado sigue funcionando.

### Alta y edición

- Sin fecha no puede haber hora de inicio, fecha u hora de fin, fecha u hora de vencimiento ni repetición. Si hay alguna: `400` en `FechaInicio`.
- Con la opción apagada, `null` o el campo ausente devuelven `400`, `FechaInicio: "La fecha de inicio es obligatoria."`. Antes `null` daba un error de conversión.
- **Con la opción prendida, no enviar `fechaInicio` equivale a enviar `null`.** En un `PUT`, eso le quita la fecha a la entrada: hay que enviarla siempre.
- `POST /api/agenda/vencimientos` sigue exigiendo la fecha de vencimiento y, por lo tanto, la de inicio.
- Las entradas de una serie y las generadas por una regla (incluido el seguimiento de cobro) no pueden quedar sin fecha: `400 Agenda.SinFechaNoPermitida`.
- **Con la corrección:** a las generadas por una regla tampoco se les puede quitar solo el vencimiento: `400 Agenda.FechaVencimientoObligatoria`. Si faltan las dos fechas, se sigue devolviendo `SinFechaNoPermitida`.

### Avisos

| Caso | Qué pasa |
|---|---|
| Alta sin fecha | No se crean avisos. Agregar uno a mano devuelve `400 Agenda.FechaBaseRecordatorioNoDisponible`. |
| Se le asigna una fecha | Se crean los avisos automáticos de la categoría, con su configuración actual, como en un alta. |
| Se le quita la fecha | Se dan de baja **todos los avisos sin atender, también los agregados a mano**, porque se calcularon desde esa fecha. Los atendidos quedan como historial. El front lo muestra y pide confirmarlo. |
| Se le vuelve a asignar una fecha | Se crean de nuevo los automáticos. Los agregados a mano no se recuperan. |
| Se cambia una fecha por otra | Sin cambios: los avisos no se recalculan. |

### Listado, estados y panel

`GET /api/agenda` suma `incluirSinFecha` (por defecto, `false`):

| Filtro de fechas | Entradas sin fecha |
|---|---|
| Sin `desde` ni `hasta` | Incluidas |
| Con `desde` o `hasta` | Excluidas. El calendario no cambia. |
| Con `desde` o `hasta`, más `incluirSinFecha=true` | Incluidas |

- Los demás filtros se aplican siempre. `soloAbiertas=true` incluye las que estén abiertas.
- Van al final en los dos órdenes, también entre páginas. Con `orden=Referencia` se ordenan entre sí por prioridad y después por id.

Consulta para Pendientes:

```
GET /api/agenda?soloAbiertas=true&orden=Referencia&incluirVencimientos=true&hasta=2026-12-30&incluirSinFecha=true&pageSize=100
```

- `estaAtrasada`, `estaVencida` y `proximaAVencer` son siempre `false`.
- El panel no las cuenta ni las incluye en `elementosProximos`, así que `fechaReferencia` **nunca es `null`**.

## 2. Evitar duplicados al reintentar un alta

`POST /api/agenda` y `POST /api/agenda/vencimientos` aceptan `claveIdempotencia`, opcional y de hasta 150 caracteres. Vacía o con solo espacios: `400`.

| Caso | Respuesta |
|---|---|
| Clave nueva | `201`, crea la entrada |
| Misma clave y mismos datos | `201` con la entrada ya creada (igual que `/aplicar`). En una serie, la primera ocurrencia. |
| Misma clave y datos distintos | `409 Agenda.ClaveIdempotenciaConOtrosDatos` |
| Sin clave | Como hasta ahora |

- **Generar un UUID por alta y repetirlo en cada reintento.** Si después de un error ambiguo el usuario cambia los datos, conservar la clave. Un `409` indica que el primer envío sí se guardó: conviene pedirle que revise la Agenda. Con una clave nueva se podría duplicar la entrada.
- Las claves no vencen y son compartidas por los dos endpoints y todos los usuarios.
- Se compara con los datos del alta original, aunque la entrada se haya editado después. En ese caso se devuelve **como está ahora**.
- No cuentan como diferencia los espacios al principio o al final del título, la descripción o la clave, ni el orden de los ids. Una descripción vacía equivale a `null`.
- El reintento funciona aunque después del alta se haya dado de baja la categoría o una relación.
- Con altas simultáneas se crea una sola entrada o serie.
- En `PUT`, la clave se valida pero no se usa. Conviene no enviarla.

## 3. Guardar el tipo de entrada

`clase`: `"Tarea" | "Cita" | "Vencimiento" | null`.

**Entradas.** Se puede enviar en el alta y la edición, y viene en el listado y el detalle:

- Alta sin `clase` o con `null`: queda en `null`. No se completa con la de la categoría.
- `PUT` sin `clase` o con `null`: conserva la guardada. Se puede cambiar, pero no volver a `null`.
- En una serie, se guarda en todas las ocurrencias.
- Las entradas que se generen con una regla desde esta versión, incluido el seguimiento de cobro, quedan como `Vencimiento`.
- Las anteriores quedan en `null`: el front las sigue deduciendo.
- La API no exige que la clase coincida con las fechas. Por ejemplo, una `Tarea` puede tener fecha de vencimiento.

**Categorías.** `clasePredeterminada` viene en:

- `tiposEntrada` de `GET /api/agenda/opciones`.
- Las respuestas de `/api/tipos-entrada-agenda`. También se puede enviar en su `POST` y `PUT`; en el `PUT`, sin valor o con `null` se conserva. Renombrar una categoría no la cambia.

La migración asigna la clase inicial según el nombre **actual** de cada categoría, en este orden:

| El nombre contiene | Clase |
|---|---|
| «tarea» | `Tarea` |
| «audiencia», «reuni», «turno» o «llamad» | `Cita` |
| «vencimiento» | `Vencimiento` |
| Ninguna de las anteriores | `null` |

«Recordatorio general» y «Seguimiento de cobro» quedan en `null`. Con `null`, el front tiene que seguir deduciendo la clase. Puede haber varias categorías con la misma clase.

## 4. Elegir los avisos automáticos en el alta (fuera de esta entrega)

**Qué pasa hoy:** al crear una entrada con fecha se agregan siempre los avisos automáticos de su categoría y, si se usa una regla, también los de la regla. En el alta solo se pueden sumar otros. Para quitar o reprogramar uno automático, hay que guardar y abrir el detalle.

**Qué tiene que decidir el estudio:** si se puede quitar un aviso automático **antes** de guardar.

Si la respuesta es sí, la API tendría que recibir esa elección en el alta y guardar todo junto. Crear la entrada y borrar los avisos después podría dejarla a medias si algo falla. Esta entrega no incluye nada de este punto.

## Migración

`20261130134533_AgendaCargaSimple`. La anterior es `20261127123300_ActualizarTextoSeguimientoCobro`.

- **`EntradasAgenda`:** `FechaInicio` acepta `null`. Suma `Clase`, `ClaveIdempotencia` (con índice único) y `HuellaIdempotencia`, las tres opcionales. También suma restricciones para la clase, para que la clave y la huella se guarden juntas y para que una entrada sin fecha no tenga horas, otras fechas ni repetición.
- **`TiposEntradaAgenda`:** suma `ClasePredeterminada`, con su restricción, y le asigna el valor inicial según el nombre.
- No cambia las fechas ni la auditoría de las entradas existentes.

## Despliegue

**Antes de empezar:** comprobar que `git rev-parse HEAD:src` devuelva el identificador de la versión corregida (ver [Estado de la rama](#estado-de-la-rama)). El front validado también tiene que tener su commit. Además, hay que revisar los [datos reales](#entradas-ya-afectadas) y tener autorización para publicar.

1. **Hacer un backup de la base** y comprobar que se puede restaurar. Ejecutar también la [consulta de entradas afectadas](#entradas-ya-afectadas), que es de solo lectura.
2. **Publicar el back con la opción apagada.** Confirmar que ninguna variable de entorno la active. La migración se aplica al iniciar. Comprobar que `GET /api/agenda/opciones` devuelva `permiteSinFecha: false`.
3. **Publicar el front** y probar altas y ediciones con fecha. Las pestañas abiertas con la versión anterior se tienen que recargar antes del paso 4.
4. **Habilitar la opción** con `Agenda__PermitirSinFecha=true` y reiniciar la API. Comprobar que `permiteSinFecha` sea `true`. Conviene hacerlo cuando los pasos 2 y 3 estén estables: **la primera tarea sin fecha limita la vuelta atrás.**

## Volver atrás

**Apagar la opción** (`false` y reinicio) siempre es posible, pero solo impide guardar entradas sin fecha. No modifica las que ya existen.

| Qué se quiere volver atrás | Sin entradas sin fecha | Con al menos una |
|---|---|---|
| Solo el front | Posible, con la opción apagada | **No:** las pantallas anteriores no admiten `null` |
| La API a `633c733`, sin revertir la migración | Posible: funciona con la base migrada | **No:** el listado sin rango y el detalle de esa entrada devuelven `500`, aunque esté completada |
| La migración | Posible, con pérdida de datos (ver abajo) | **No:** falla con el error `23502` de PostgreSQL y no cambia nada |

Cuentan las entradas en **cualquier estado**, también las completadas y las canceladas. Para saber cuántas hay:

```sql
SELECT count(*) FROM "EntradasAgenda" WHERE "FechaInicio" IS NULL;
```

**Si hay alguna**, seguir estos pasos con la API y el front nuevos:

1. Apagar la opción y reiniciar la API, para que no se creen más.
2. Asignarle a cada una una fecha **definida por el estudio**. No hace falta reabrirla. Al asignarla, se crean los avisos automáticos de su categoría, que pueden aparecer enseguida si ya pasaron. No usar SQL para poner una fecha cualquiera.
3. Comprobar que la consulta devuelva `0`.

**Si se vuelve a la API anterior**, ignora `claveIdempotencia`: **reintentar un alta puede duplicarla**, aunque se haya creado con la API nueva. Antes del cambio, hay que pedir que se terminen las altas en curso y que se recarguen las pestañas. En la prueba, editar una entrada con la API anterior no borró su clase.

**Revertir la migración no hace falta para volver a la API anterior.** Si igual se decide hacerlo:

- Se pierden las clases de entradas y categorías, incluidas las configuradas a mano, y las claves. Si se vuelve a aplicar, solo se asignan otra vez las clases iniciales de las categorías, según su nombre. Las entradas quedan sin clase ni clave.
- Hacer otro backup, detener **todas** las instancias de la API y revertir desde este código hasta `20261127123300_ActualizarTextoSeguimientoCobro`. La versión anterior no incluye esta reversión.
- Iniciar después la API anterior. Si se inicia la nueva, vuelve a aplicar la migración.

**Volver a `633c733` o a `93a77df` también quita la corrección:** se puede volver a borrar el vencimiento, y si hay alguna entrada afectada vuelven los errores `500`. Antes de volver atrás, ejecutar la [consulta](#entradas-ya-afectadas) y cargar los vencimientos que falten, definidos por el estudio.

Restaurar el backup previo al despliegue también vuelve atrás la base, pero **se pierde todo lo cargado desde entonces**, no solo lo de Agenda.

## Corrección: vencimiento de las entradas de regla

### El fallo

Se reprodujo con la API real, en bases aisladas y con la opción en `false`. `633c733`, la versión de `origin/main`, y `93a77df` dan el mismo resultado: **el fallo es anterior a esta entrega y no depende de la opción.**

`PUT /api/agenda/{id}` permitía quitarle solo el vencimiento a una entrada generada por una regla: devolvía `200` y lo guardaba. Por el código del front, se puede hacer desde la pantalla: pasar la entrada a Tarea y borrar «Fecha límite» en «Más opciones». Backend no lo probó en el navegador.

| Después de quitarlo | `633c733` y `93a77df` | Con la corrección, si ya faltaba |
|---|---|---|
| Regla: reintentar `/aplicar` con la misma clave | `500` | `201`, la misma entrada |
| Cobro: detalle del expediente | `500` | `200` |
| Cobro: `GET /api/expedientes` y `GET /api/expedientes/cobro`, si la página incluye ese expediente | `500` **en toda la página** | `200`, con todos los expedientes |
| Cobro: filtro de no vencidos | `200`, pero **omite el expediente** | `200`, lo incluye si no está vencido o si el seguimiento está cerrado |
| Cobro: filtro de vencidos (por código y tests, no por HTTP) | Nunca lo incluye | Lo incluye si está abierto y vencido |
| Cobro: editar la carátula | `500`, **pero el cambio se guarda** | `200` |
| Cobro: repetir el mismo envío | `500` | `200`, sin duplicar el seguimiento |

La Agenda, su detalle y el panel siguieron respondiendo `200`. Al volver a cargar el vencimiento, las consultas de cobro funcionaron otra vez.

### Qué cambia

- **No se puede quitar:** si la entrada es de una regla y tiene vencimiento, quitarlo devuelve `400 Agenda.FechaVencimientoObligatoria` y no guarda nada. El front ya muestra ese código en el campo de vencimiento. Cambiarlo por otra fecha sigue permitido. Las entradas manuales no cambian.
- **Si ya faltaba:** la entrada se puede editar sin cargarlo, para no obligar a inventar una fecha. Una vez cargado, no se puede volver a quitar.
- **Consultas:** si falta, `fechaSeguimiento` y `fechaCalculada` usan la fecha con la que la entrada figura en Agenda: la de fin o, si no hay, la de inicio. Los días, el orden y los filtros de cobro usan la misma. **Esa fecha evita el error, pero puede no ser el vencimiento legal:** el estudio tiene que revisarla. `entrada.fechaVencimiento` sigue en `null`, y Agenda la muestra como atrasada, no como vencida.
- **Cómo identificar la fecha de respaldo** (acordado con front):
  - **Cobro:** `envioCobro` suma `fechaVencimiento`, que viene siempre, aunque sea `null`, en todas las respuestas con `envioCobro`. Si es `null`, falta el vencimiento y `fechaSeguimiento` es de respaldo. Si tiene valor, las dos fechas coinciden.
  - **Reintento de `/aplicar`:** no cambia. Si `entrada.fechaVencimiento` es `null`, `fechaCalculada` es de respaldo.
  - **Si `envioCobro.fechaVencimiento` no viene,** la API es anterior (`633c733` o `93a77df`). Esas versiones fallan si falta el vencimiento, así que toda `fechaSeguimiento` que devuelven es la guardada.
  - **En pantalla:** con `null`, el front no muestra la fecha como vencimiento, no usa «Vencido» ni los días, y no la copia a ningún campo. Indica que el estudio tiene que definirlo. Si muestra la fecha, aclara que es solo una referencia de Agenda.
  - **Filtro de vencidos:** `seguimientoVencido`, los días, el orden y los filtros siguen usando la fecha de respaldo, para que ningún caso quede oculto. Por eso, un expediente puede aparecer entre los vencidos sin la etiqueta «Vencido».
- La marca no se guarda: al cargar el vencimiento, `fechaVencimiento` deja de ser `null`.
- **Solo suma ese campo** a las respuestas. No agrega migraciones ni modifica datos guardados.

### Entradas ya afectadas

Como `633c733` lo permite, puede haber entradas así en los datos reales. **La revisión está autorizada, pero todavía no se hizo:** falta el acceso a la base de Railway. No se sabe cuántas entradas hay ni cuáles son. No se usaron las credenciales del proyecto ni los backups.

Esta consulta es de solo lectura. [`scripts/consultar-vencimientos-faltantes.sql`](../scripts/consultar-vencimientos-faltantes.sql) tiene la misma, dentro de una transacción `READ ONLY` que termina con `ROLLBACK`. Se probó en bases temporales. La cantidad de afectadas es la cantidad de `EntradaAgendaId` distintos:

```sql
SELECT e."EntradaAgendaId", e."Titulo", e."Estado", e."FechaInicio", e."FechaFin",
       r."Nombre" AS "Regla", g."FechaBase", c."ExpedienteId" AS "ExpedienteDeCobro"
FROM "EntradasAgenda" e
JOIN "AgendaGeneracionesReglas" g ON g."EntradaAgendaId" = e."EntradaAgendaId"
JOIN "ReglasVencimiento" r ON r."ReglaVencimientoId" = g."ReglaVencimientoId"
LEFT JOIN "EnviosCobroExpedientes" c
       ON c."AgendaGeneracionReglaId" = g."AgendaGeneracionReglaId" AND c."Activo"
WHERE e."FechaVencimiento" IS NULL
ORDER BY e."EntradaAgendaId";
```

Si `ExpedienteDeCobro` tiene un valor, esa entrada puede estar causando errores `500` en la versión publicada. El estudio tiene que definir cada vencimiento, que se carga editando la entrada. **No hay que copiar la fecha de inicio ni la de fin**, ni por SQL ni desde la pantalla.

### Validación de front

**Terminada el 30/11/2026, con todos los controles de la ejecución final aprobados.** Se usó la API corregida y bases descartables, sin datos reales. Primero se probó con la opción prendida y después apagada, sobre las mismas bases:

| Opción | Carga simple | Contrato | Respuestas demoradas | Vencimiento de regla |
|---|---|---|---|---|
| Prendida | 142/142 | 77/77 | 33/33 | 131/131 |
| Apagada | 142/142 | 41/41 | 33/33 | 131/131 |

- **Versión:** después de la última prueba, front y backend compararon la huella y el identificador de `src`. Los dos coinciden con los de [Estado de la rama](#estado-de-la-rama). Los DLL probados se compilaron de esa versión; front no los volvió a compilar.
- **Vencimiento de regla** es el script nuevo, `vencimiento-de-regla.mjs`. Se corrió en escritorio y celular, con los casos acordados:
  - rechazo al quitar el vencimiento, conservando lo escrito
  - cambio por otra fecha y entradas manuales
  - seguimientos sin vencimiento con fecha de respaldo pasada, futura o ya completados
  - reintentos
  - carga del vencimiento, que después no se puede quitar

  Los casos dañados se crearon con `93a77df` y `PUT`, sin SQL, y reprodujeron los errores `500`. Con la API corregida, ninguna pantalla recibió un `500`.
- **Repeticiones:** hubo dos corridas anteriores de ese script: una de 114/115, solo con la opción apagada y sin llegar a probar la ficha en celular, y otra de 125/131 en cada configuración. Según front, las fallas eran del script. Las corrigió y repitió todo con casos nuevos. Las otras tres pruebas se corrieron una sola vez con esta versión.
- **Fallo corregido en front:** al abrir «Ver seguimiento» desde cobro, una entrada sin vencimiento podía decir «Atrasada: era para el…».
- **Revisión de backend:** comparó los totales con los archivos de resultados, pero no repitió las pruebas de navegador. En la base de casos dañados no encontró envíos activos, generaciones ni claves duplicados. Tampoco encontró la contraseña ni la clave JWT descartables en los archivos revisados de los dos repos.

**Queda para revisar:**

- **Agenda y panel:** ahí, una entrada de regla sin vencimiento puede seguir diciendo «Atrasada: era para el…» con su fecha guardada. El contrato no informa que viene de una regla, así que el front no la puede distinguir de una manual. **Falta decidir si se agrega otro campo.** Hacerlo cambia `src` y requiere repetir las pruebas afectadas.
- **Log de la API:** con la opción apagada quedó una línea `fail:` de conexión de Entity Framework (`Database.Connection[20004]`). Según front, no tiene una excepción asociada, ni hubo errores del middleware o respuestas 5xx. Podría ser una consulta cancelada por el navegador, pero **no se confirmó la causa**. El log de PostgreSQL tampoco permitió confirmarla.

No se volvió a probar `633c733` en el navegador con los últimos cambios del front. Un test unitario cubre el caso en que `fechaVencimiento` no viene. El detalle está en `docs/qa/agenda-carga-simple/README.md`, sección «Vencimientos de entradas de regla», en el repo de front. Al cerrar este brief, los cambios del front no tenían commit.

**El commit de la corrección tiene el mismo `src` que validó front:** `git rev-parse HEAD:src` tiene que devolver el identificador de la versión corregida.

## Estado de la rama

Al 30/11/2026, después de `git fetch`:

- **Integración:** `origin/main` apunta a `633c733`, que es el padre directo de `93a77df`. Antes de la corrección, la rama tenía un commit más y ninguno menos, así que **no hubo nada que integrar**. No se hizo merge, rebase ni reset. La rama `main` local sigue en `4bf8624`, un commit atrás, y no se modificó.
- **Rama `feat/origen-avisos`:** la corrección, sus tests, el script de consulta y esta actualización del brief van en el commit siguiente a `93a77df`. No se hizo push, merge a `main` ni despliegue. La opción sigue en `false` en `appsettings.json`.
- **Origen de los avisos y textos de cobro:** se conservan. Las migraciones `20261127123217_RegistrarOrigenAvisos` y `20261127123300_ActualizarTextoSeguimientoCobro` son iguales a las de `633c733`, igual que la entidad, la configuración y la respuesta de los avisos. También se actualizó una base creada por `633c733`, con avisos de los cuatro orígenes (tres se agregaron por SQL). Primero se usó `93a77df` y después la corrección, antes de sumar `fechaVencimiento`, que no cambia la base. No cambiaron los avisos, las reglas, las notas de las entradas ni el historial de migraciones anteriores.

| Versión | `src` en Git | Huella SHA-256 de `src` | Validación de front |
|---|---|---|---|
| `93a77df` | `8bf09bd7171a48dc60567f958907f440e6d71481` | `068c33571f9f3eca938f240af9d87019c831064be14e71ba961c2f47402acc0a` | Completa |
| `93a77df` + corrección (commit siguiente) | `0f24621eac36690f74497582a46350be3095d76f` | `41a5efc42fcb96e72ae48dc55a2a286233d79e78d2a9e03b751241368671cb41` | **Completa** |

- **Huella SHA-256:** se calcula con el comando del informe de front, sobre esta carpeta, sin `bin` ni `obj` (371 archivos). Depende de los finales de línea: en una copia nueva puede ser otra aunque el código sea el mismo.
- **Identificador de Git:** no depende de la copia local, pero `git rev-parse HEAD:src` no incluye los cambios sin commit. **Si devuelve el valor de `93a77df`, falta la corrección.**

La huella anterior, `a9eef1ec…`, no incluía `envioCobro.fechaVencimiento`. Fue reemplazada y front no llegó a probarla.

**Si `src` vuelve a cambiar,** hay que avisar a front, acordar qué pruebas repetir y actualizar los valores.

## Resultados de las pruebas

**Backend, con la corrección**, en un PostgreSQL 18 temporal y bases aisladas:

- **Tests:** 90/90, sin omitidos; 4 son nuevos. En `93a77df` fallan los 3 que cubren el fallo. El otro, que comprueba que las entradas manuales no cambian, pasa en las dos versiones.
- **HTTP, con la opción apagada:** se probó el mismo caso con `633c733`, `93a77df` y la corrección. Las dos primeras dieron los mismos errores. Con la corrección no hubo ningún `500`, tampoco con entradas que ya habían perdido el vencimiento. `envioCobro.fechaVencimiento` vino en el detalle, los dos listados y las respuestas del `PUT`: con `null` si faltaba y con la fecha después de cargarla. El seguimiento de cobro se probó con dos expedientes, para comprobar el efecto sobre el otro.
- **Controles generales:** 20/20, con la opción apagada y prendida (solo en la base de prueba), sin errores no controlados en el log.
- **Datos ya publicados:** se conservan (ver [Estado de la rama](#estado-de-la-rama)). El modelo no tiene cambios que requieran otra migración.

**Backend, con `93a77df`.** Las pruebas de vuelta atrás, reversión y conservación de datos no se repitieron con la corrección, que no modifica las migraciones:

- **Tests:** 86/86, sin omitidos; 17 son nuevos. Incluyen 8 altas simultáneas de una serie con la misma clave, que crearon una sola.
- **HTTP:** 20/20 controles, con la opción apagada y prendida, sin errores no controlados en el log.
- **Vuelta atrás:** se alternaron `633c733` y la versión nueva sobre la misma base, sin y con una tarea sin fecha (completada y abierta). De ahí salen los límites de la API anterior y el duplicado al repetir una clave.
- **Reversión de la migración:** con una entrada sin fecha, falla y la deja sin fecha. Sin ninguna, funciona. Después, la API anterior respondió bien y la nueva volvió a aplicar la migración.
- **Conservación de datos:** antes de la integración se aplicó, revirtió y volvió a aplicar la migración sobre entradas anteriores, sin cambios en sus fechas ni en su auditoría. También se probó con categorías renombradas y propias. Desde entonces, en la migración solo cambió un comentario.

**Front, con la corrección:** ver [Validación de front](#validación-de-front).

**Front, con `93a77df`; no incluye la corrección** (según su informe de QA, `docs/qa/agenda-carga-simple/README.md` en el repo de front). Backend comparó los totales con los archivos de resultados, pero no repitió estas pruebas:

| API | Carga simple | Contrato | Respuestas demoradas |
|---|---|---|---|
| Anterior (`633c733`) | 142/142 | 7/7 | 33/33 |
| Nueva (`93a77df`), opción apagada | 142/142 | 41/41 | 33/33 |
| Nueva (`93a77df`), opción prendida | 142/142 | 77/77 | 33/33 |

Además, pasaron 82 de sus 83 tests unitarios. Según front, el que falla ya fallaba antes y no tiene relación con Agenda.

**Sin probar:** una copia de datos reales, dispositivos reales, los casos nuevos en tablet, el entorno publicado, la restauración de un backup y los scripts de `scripts/`. El límite de volver al front anterior lo informó front; backend no lo probó.
