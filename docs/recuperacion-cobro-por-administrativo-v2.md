# Plan de recuperación: cobro por administrativo v2

Qué hacer si falla el despliegue de cobro por administrativo v2, o si aparece un problema después. Complementa el procedimiento general de [postgresql-backups.md](postgresql-backups.md#recuperación-ante-un-incidente).

## Qué cambia en la base

La migración `20261223132335_CobroPorAdministrativo`:

- agrega columnas a `EnviosCobroExpedientes` y a `TiposExpedienteAdministrativo`, con sus índices, restricciones y la clave foránea a `Casos`;
- asigna un administrativo (`CasoId`) a cada envío existente;
- marca el tipo SENTENCIA JUDICIAL con su código.

No borra ni modifica ningún otro dato existente. Lo verificamos sobre una copia del backup real: ver la [evidencia](qa/cobro-por-administrativo-v2/migracion/README.md).

La API aplica las migraciones al arrancar (`MigrateAsync` en `Program.cs`). EF ejecuta cada migración dentro de una transacción, así que si la migración falla, PostgreSQL deshace todos sus cambios.

## Antes de desplegar

1. Ejecutar una copia manual con el workflow **PostgreSQL backup** y esperar a que termine bien. Ese workflow también verifica la restauración. Anotar la hora y el nombre del artefacto. Las copias diarias pueden tener hasta 24 horas de antigüedad.
2. Anotar el commit del backend que está en producción y el despliegue del frontend publicado (hoy, `e052386`).
3. Comprobar que el script generado tiene el SHA-256 que figura en la evidencia, para asegurarse de que se despliega la misma migración que se probó.
4. Comprobar en producción, con la consulta de abajo, que todo envío tiene algún caso vinculado a su judicial. Si no, la migración se detiene con el error `envíos de cobro sin administrativo vinculado` y la API no arranca.

   ```sql
   SELECT e."EnvioCobroExpedienteId" FROM "EnviosCobroExpedientes" e
   WHERE NOT EXISTS (SELECT 1 FROM "CasosExpedientes" ce WHERE ce."ExpedienteId" = e."ExpedienteId");
   ```

   Tiene que devolver 0 filas.

## Orden

1. **Backend.** Las rutas anteriores mantienen funcionando el frontend publicado.
2. **Comprobación.** Revisar el arranque y la migración aplicada, que el frontend publicado lista Cobro y que el log `Mantaras.Juridico.Cobro.RutasAnteriores` registra las llamadas.
3. **Frontend nuevo.**

## Si algo falla

**Prioridad: corregir hacia adelante.** Una vez aplicada la migración, no hay forma de volver atrás sin pérdida. El camino normal es desplegar un backend corregido sobre la misma migración. Mientras tanto, si hace falta, se puede volver al frontend publicado, que sigue funcionando con las rutas anteriores.

| Situación | Qué hacer |
|---|---|
| La migración falla al arrancar. | PostgreSQL deshace la transacción y la base queda como estaba. Volver a desplegar el commit anterior del backend y corregir la causa; por ejemplo, vincular un administrativo a los judiciales que informa el error. |
| El problema está solo en el frontend nuevo. | Volver a desplegar el frontend publicado. El backend es compatible con los dos frontends y no hay que tocar la base. |
| El problema está en el backend y la migración ya se aplicó. | Corregir hacia adelante: desplegar un backend corregido con la misma migración. |

### Volver al backend anterior: solo como excepción

Esto **no es una reversión sin pérdida**. Considerarlo solo si no se puede corregir hacia adelante en un plazo aceptable.

- **`Down` de la migración**, con `dotnet ef database update 20261217211948_SeguimientoMovimiento` o con el script de reversión generado.
  - Solo sirve si nadie registró ni anuló envíos desde el despliegue. Si encuentra envíos con plazo, clave o anulación, o un judicial con más de un envío activo, se niega a correr. Cualquier envío registrado después del despliegue tiene plazo, incluso si se registró por la ruta anterior.
  - Aun en ese caso, pierde datos: borra el administrativo asignado a cada envío, el código del tipo SENTENCIA JUDICIAL y las columnas nuevas.
  - Antes de correrlo, tomar una copia del estado actual.
- **Restaurar la copia previa al despliegue**, siguiendo [postgresql-backups.md](postgresql-backups.md#recuperación-ante-un-incidente). La copia no tiene nada de lo que se escribió después: envíos, anulaciones, y también casos, judiciales, clientes, Agenda, observaciones y cualquier otro dato de cualquier pantalla. Para no perder esas escrituras:
  1. Antes de restaurar, detener la escritura: poner la aplicación en mantenimiento o bajar la API, para que no haya escrituras nuevas durante la recuperación.
  2. Tomar una copia completa del estado actual de producción y verificar que se puede restaurar.
  3. Restaurar la copia previa en una base nueva, sin pisar la actual.
  4. Comparar las dos bases para identificar todas las escrituras posteriores a la copia previa:
     - en las tablas de entidades que heredan `AuditableEntity` (casos, judiciales, clientes, envíos, Agenda, avisos, reglas, catálogos, etc.), por `FechaCreacion` y `FechaModificacion`, con `UsuarioCreacion` y `UsuarioModificacion`;
     - en las tablas de vínculo, que no tienen fechas (`CasosClientes`, `CasosExpedientes`, `EntradasAgendaCasos`, `EntradasAgendaClientes`, `EntradasAgendaExpedientes` y `EntradasAgendaResponsables`, entre otras), comparando la tabla completa por clave;
     - las bajas físicas solo aparecen comparando por clave, en cualquier tabla.
  5. Decidir cómo trasladar cada escritura a la base restaurada: por script revisado o cargándola a mano. Los envíos con plazo o con anulación no existen en el esquema anterior, así que hay que definir con el estudio cómo se registran.
  6. Aplicar las escrituras trasladadas sobre la base restaurada y comparar las cantidades por tabla con la copia del estado actual antes de reabrir la escritura.
  7. Recién entonces, apuntar producción a la base recuperada.
  8. Conservar la copia del estado previo a la restauración hasta confirmar que no falta nada. Lo que no se pueda trasladar queda solo en esa copia.

Cuanto más tiempo pasa desde el despliegue, más escrituras hay que trasladar. Por eso la decisión de no corregir hacia adelante tiene que tomarse pronto, y aun así implica trabajo manual y riesgo de perder datos.

## Después de cualquier recuperación

- Comprobar que el frontend publicado lista Cobro y que los envíos 1, 2 y 3 siguen retirados, sin seguimientos reabiertos.
- Registrar la fecha, la causa, la copia que se usó si hubo restauración, y el resultado.
