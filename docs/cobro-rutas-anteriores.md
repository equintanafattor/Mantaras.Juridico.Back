# Rutas anteriores de Cobro

El circuito de cobro por administrativo reemplaza las rutas de Cobro que usa el frontend publicado. Esas rutas se mantienen por un tiempo. Así el backend se puede desplegar antes que el frontend nuevo, y el frontend publicado sigue funcionando sin cambios. Por dentro usan la lógica nueva.

## Rutas y reemplazos

| Ruta anterior | Reemplazo |
|---|---|
| `GET /api/expedientes/cobro` | `GET /api/cobro` (una fila por administrativo) |
| `GET /api/expedientes/cobro/exportar` | `GET /api/cobro/exportar` (con selección de columnas) |
| `PATCH /api/expedientes/{id}/quitar-de-cobro` | `POST /api/envios-cobro/{id}/anular`, un envío por vez |
| `PUT /api/expedientes/{id}` con `envioCobro` | `POST /api/casos/{casoId}/envios-cobro` |

Las demás llamadas de `PUT /api/expedientes/{id}`, con `envioCobro` en null o sin mandarlo, no son rutas anteriores: siguen vigentes.

Cada respuesta de una ruta anterior:

- trae el header `Link: </api/cobro>; rel="successor-version"`;
- deja una entrada de información en el log, con la categoría `Mantaras.Juridico.Cobro.RutasAnteriores` y el texto `Ruta anterior de cobro usada: {Metodo} {Ruta}`.

Todavía no se manda `Deprecation` ni `Sunset`, porque no hay fecha de retiro. Cuando se acuerde una, conviene agregarlos en `RutaAnteriorCobroAttribute`.

## Reglas de compatibilidad

- **Formato:** es el mismo que antes: `ExpedienteCobroResponse` y `EnvioCobroResponse`, con los mismos filtros, la misma paginación, los mismos códigos de error y el Excel fijo de 13 columnas. Si se mandan `columnas` al Excel anterior, responde 400 `Exportacion.SeleccionNoDisponible`.
- **Envío de un judicial:** el campo `envioCobro` de las rutas anteriores, y también el de `ExpedienteResponse` y su detalle, muestra el envío vigente más reciente. Si no hay ninguno vigente, muestra el último que se retiró o anuló.
- **Anulados:** un envío anulado se muestra como `retirado: true`, con `fechaRetiro` y `usuarioRetiro` tomados de la anulación. El frontend publicado no conoce las anulaciones, y así no ofrece retirar ni volver a registrar ese envío. Los campos `estado` y `anulado*` conservan el dato real.
- **PUT con `envioCobro`:**
  - Si el judicial no tiene envíos, registra uno, pero solo si el administrativo es inequívoco:
    - el único administrativo SENTENCIA JUDICIAL vinculado al judicial, aunque haya otros administrativos;
    - si no hay ninguno SENTENCIA JUDICIAL, el único administrativo vinculado.
  - Si hay más de un SENTENCIA JUDICIAL vinculado, o ninguno y varios administrativos, responde 400 `Expedientes.EnvioCobroAdministrativoAmbiguo` y no guarda nada de la edición. El envío se registra desde el administrativo que corresponda, con el circuito nuevo.
  - Si el judicial no está vinculado a ningún administrativo, responde 400 `Expedientes.EnvioCobroSinAdministrativo`.
  - El plazo es el de la regla `SEGUIMIENTO_COBRO_JUDICIAL`, que hoy es de 120 días judiciales.
  - Si se repiten el tipo y la fecha del envío que se muestra, no cambia nada.
  - Si los datos son otros, responde 400 `Expedientes.EnvioCobroYaRegistrado`, aunque ese envío esté anulado o retirado.
  - Dos PUT al mismo tiempo registran un solo envío.
- **Quitar de cobro:**
  - Si el judicial tiene un solo envío vigente, lo retira y cancela su seguimiento abierto. Responde con ese envío.
  - Si tiene más de uno vigente (solo puede pasar con el circuito nuevo), responde 400 `Expedientes.QuitarDeCobroVariosEnvios` sin tocar nada: cada envío se gestiona desde su administrativo.
  - Los anulados y los ya retirados no se tocan.
  - Si se repite, no cambia nada.
  - Si el judicial nunca tuvo envíos, responde 400 `Expedientes.EnvioCobroNoRegistrado`.
- **Históricos migrados:** los envíos 1, 2 y 3 están retirados y no tienen plazo. En las rutas anteriores se ven igual que antes de la migración. La migración los asignó con su propia regla (ver [la evidencia](qa/cobro-por-administrativo-v2/migracion/README.md)); las reglas de arriba valen solo para envíos nuevos.

Las pruebas están en `tests/Mantaras.Juridico.Tests/ContratoAnterior/`. Son copias de las pruebas del contrato anterior más las de convivencia entre los dos contratos.

## Cuándo retirarlas

Se pueden retirar cuando se cumplan estas tres condiciones:

1. El frontend nuevo, que usa `/api/cobro`, está desplegado en producción, y no queda ningún otro cliente de las rutas anteriores: frontends viejos en caché, previews de Vercel apuntando a producción, scripts o integraciones.
2. El log `Mantaras.Juridico.Cobro.RutasAnteriores` no registra ningún uso durante un período acordado. Se sugieren al menos 2 semanas hábiles, o un ciclo completo de uso del área de cobro.
3. Se acordó una fecha y, de ser posible, se anunció antes con `Deprecation` y `Sunset`.

El retiro va en un despliegue propio y comprende:

- quitar las acciones marcadas con `[RutaAnteriorCobro]`, el atributo, `BuscarCobroAsync`, `QuitarDeCobroAsync`, el registro de envío dentro de `ActualizarAsync` y lo que usan solo ellos en los repositorios;
- decidir qué hace un PUT con `envioCobro` distinto de null. Se sugiere responder 400 `Expedientes.EnvioCobroDesdeAdministrativo`;
- borrar `tests/.../ContratoAnterior/` y adaptar las pruebas que usan PUT con envío;
- decidir si `envioCobro` sigue en `ExpedienteResponse`, o si se deja solo `enCobro` y `enviosCobro[]`, y actualizar el brief del frontend.

Retirar las rutas no requiere migración de base de datos.
