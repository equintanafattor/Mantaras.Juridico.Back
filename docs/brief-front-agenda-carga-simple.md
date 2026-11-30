# Brief final de backend: carga simple de Agenda

30/11/2026. Responde al brief de front de `feat/agenda-carga-simple`, que ya integró los puntos 1 a 3 y terminó la regresión.

- **Opción para habilitar tareas sin fecha:** `Agenda:PermitirSinFecha` (variable de entorno `Agenda__PermitirSinFecha`). **Valor predeterminado: `false`.** Se lee al iniciar la API: para cambiarla, hay que reiniciarla.
- **Migración:** una, `20261130134533_AgendaCargaSimple`. Se aplica sola al iniciar la API, aunque la opción esté apagada.
- **Código:** es el mismo que probó front (ver [Versión probada](#versión-probada)).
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

1. **Hacer un backup de la base** y comprobar que se puede restaurar.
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

Restaurar el backup previo al despliegue también vuelve atrás la base, pero **se pierde todo lo cargado desde entonces**, no solo lo de Agenda.

## Versión probada

La huella de `src` coincide con la que informó front: 371 archivos, sin `bin` ni `obj`. `src` es igual al que probó, así que no hace falta repetir sus pruebas.

`068c33571f9f3eca938f240af9d87019c831064be14e71ba961c2f47402acc0a`

Esa huella depende de los finales de línea: una copia nueva del repo puede dar otra aunque el código sea el mismo. Para comparar el commit, usar el identificador de `src` en Git, que no depende de la copia local:

```bash
git rev-parse HEAD:src
# 8bf09bd7171a48dc60567f958907f440e6d71481
```

**Si cambia `src`, no publicar:** hay que avisar a front, acordar qué pruebas repetir y actualizar los dos valores.

## Resultados de las pruebas

**Backend**, sobre el código con esa huella y en un PostgreSQL 18 temporal:

- **Tests:** 86/86, sin omitidos; 17 son nuevos. Incluyen 8 altas simultáneas de una serie con la misma clave, que crearon una sola.
- **HTTP:** 20/20 controles, con la opción apagada y prendida, sin errores no controlados en el log.
- **Vuelta atrás:** se alternaron `633c733` y la versión nueva sobre la misma base, sin y con una tarea sin fecha (completada y abierta). De ahí salen los límites de la API anterior y el duplicado al repetir una clave.
- **Reversión de la migración:** con una entrada sin fecha, falla y la deja sin fecha. Sin ninguna, funciona. Después, la API anterior respondió bien y la nueva volvió a aplicar la migración.
- **Conservación de datos:** antes de la integración se aplicó, revirtió y volvió a aplicar la migración sobre entradas anteriores, sin cambios en sus fechas ni en su auditoría. También se probó con categorías renombradas y propias. Desde entonces, en la migración solo cambió un comentario.

**Front** (según su informe de QA, `docs/qa/agenda-carga-simple/README.md` en el repo de front). Backend comparó los totales con los archivos de resultados, pero no repitió estas pruebas:

| API | Carga simple | Contrato | Respuestas demoradas |
|---|---|---|---|
| Anterior (`633c733`) | 142/142 | 7/7 | 33/33 |
| Nueva, opción apagada | 142/142 | 41/41 | 33/33 |
| Nueva, opción prendida | 142/142 | 77/77 | 33/33 |

Además, pasaron 82 de sus 83 tests unitarios. Según front, el que falla ya fallaba antes y no tiene relación con Agenda.

**Sin probar:** una copia de datos reales, el entorno publicado, la restauración de un backup y los scripts de `scripts/`. El límite de volver al front anterior lo informó front; backend no lo probó.

**Riesgo anterior a esta entrega, sin reproducir ni modificar:** si se edita una entrada generada por una regla y se le quita el vencimiento pero no la fecha de inicio, podrían fallar operaciones que dan por hecho que el vencimiento existe, en las reglas y en el seguimiento de cobro. Corregirlo cambiaría `src`, así que queda para otra entrega.
