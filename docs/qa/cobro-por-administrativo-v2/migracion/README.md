# Evidencia: migración `CobroPorAdministrativo` sobre copias del backup real

Prueba de la migración `20261223132335_CobroPorAdministrativo` sobre copias aisladas de dos backups diarios de producción, hecha el 2026-12-23:

- `postgres-daily-20261218-124511`: dos copias (`copia-1/` y `copia-2/`);
- `postgres-daily-20261223-134831`: una copia, con el código del commit `58aaf40` (`backup-20261223/`).

Esta carpeta no tiene datos personales. Solo contiene identificadores internos, cantidades, fechas de envío y de Agenda, estados y huellas md5. Las consultas que las generaron están en `consultas/`.

## Origen

- Se restauró el backup del 18/12 en el volumen `mantaras-restore-20261218-data`, que no se modificó. Su huella de archivos sigue igual antes y después de las pruebas: [huella-volumen-restaurado.txt](huella-volumen-restaurado.txt).
- Cada copia se armó a partir de ese volumen, montado en solo lectura.
- `script-aplicado.sql` es el resultado de `dotnet ef migrations script 20261217211948_SeguimientoMovimiento 20261223132335_CobroPorAdministrativo`. Su SHA-256, tal como lo genera EF en Windows (con BOM y CRLF), es `f431b7aee552a44c1b97bb0137a34c9cf62c9aa1ab190b1cf1c102bd9708e2e6`. Sin BOM y con LF, que es como puede quedar al sacarlo de git en otro sistema, es `db8bfc861e45e5ed1d788efb7ff0b99e3355645df37f090568e8625ff5550ebe`; se calcula con `tr -d '\r' < script-aplicado.sql | sed '1s/^\xEF\xBB\xBF//' | sha256sum`. El script de la primera copia era idéntico, salvo el BOM.

## Consultas

| Archivo | Qué mide |
|---|---|
| `consultas/huellas.sql` | Cantidad de filas y md5 de cada tabla completa: casos, judiciales, vínculos, clientes, Agenda, avisos, observaciones, reglas, feriados, juzgados, catálogos y usuarios. Para envíos y tipos de administrativo, solo las columnas originales. |
| `consultas/envios.sql` | Por envío: judicial, documento, fecha, retiro, seguimiento, estado y fecha de la entrada de Agenda, cantidad de avisos y casos del judicial. |
| `consultas/detalle.sql` | md5 por fila de todo lo vinculado a los envíos: envío, seguimiento, entrada, avisos y vínculos de la entrada y del judicial. Para el vínculo caso-judicial, el `id` es `judicial * 100000 + caso`. |
| `consultas/nuevas.sql` | Solo después de migrar: columnas nuevas de cada envío, código del tipo y seguimientos creados. |
| `consultas/filas.sql` | md5 por fila de casos, judiciales y vínculos caso-cliente y caso-judicial. Sirve para ver altas, bajas y modificaciones entre dos bases. |
| `consultas/huerfanos.sql` | Registros huérfanos: envíos sin judicial o sin seguimiento, seguimientos sin entrada, avisos sin entrada, vínculos con un extremo inexistente y casos con un tipo inexistente. |
| `consultas/asignacion.sql` | Solo después de migrar: envíos sin caso o con un caso no vinculado a su judicial, tipos con código SENTENCIA JUDICIAL, y caso y plazo de cada envío. |

## Resultados con el backup del 18/12

**Copia 1** (`copia-1/`). Las huellas antes y después solo difieren en la fila de migraciones aplicadas, que pasa de 29 a 30. Los envíos no cambian.

Después se usó para pruebas HTTP, que pasaron 27/27. Esas pruebas le agregaron un usuario y un rol de QA, y un envío de prueba en el caso 30, que después se anuló. Por eso esta copia ya no es una copia limpia.

**Copia 2** (`copia-2/`). Se armó limpia a partir del volumen restaurado y no tiene escrituras de QA.

- Antes de migrar, sus huellas y sus envíos coinciden con los de la copia 1.
- Después de migrar:
  - **Huellas:** solo cambia la fila de migraciones aplicadas.
  - **Detalle por fila:** sin cambios en los 3 envíos, los 3 seguimientos, las 3 entradas, los 6 avisos, los 3 vínculos de entrada con judicial, los 3 de entrada con caso y los 4 de caso con judicial. Ninguna de esas entradas tiene vínculos con clientes.
  - **Envíos:** se conservan las fechas, los retiros, las entradas canceladas (estado 5) y las fechas de Agenda.
  - **Asignación** (`despues-nuevas.txt`):

    | Envío | Judicial | Caso asignado | Casos vinculados al judicial |
    |---|---|---|---|
    | 1 | 10 | 30 (SENTENCIA JUDICIAL) | 10 y 30 |
    | 2 | 1 | 1 | 1 |
    | 3 | 22 | 26 | 26 |

    Cada caso asignado ya estaba vinculado a su judicial.
  - **Plazo, clave y anulación:** los tres envíos quedan sin plazo, que se muestra como «Plazo no registrado», sin clave de solicitud y sin anulación.
  - **Seguimientos:** no se creó ninguno nuevo.
  - **Tipos:** el tipo 10 queda con código `SENTENCIA_JUDICIAL`.

## Resultados con el backup del 23/12

**Origen**
- Backup `postgres-daily-20261223-134831`, de la ejecución programada `51347867376` del workflow **PostgreSQL backup** (artefacto `17667494735`, 23/12 a las 13:48 UTC).
- SHA-256 del archivo cifrado: `fae8c8d7ea06f277bef44f63cfb60c0fa926c878ef59338226962f9c96875128`. Coincide con el que publicó el workflow.
- Se restauró con `restaurar-aislado.ps1` en el volumen `mantaras-restore-20261223-data`, que no se modificó. Su huella de archivos es la misma antes y después de la prueba: [backup-20261223/huella-volumen-restaurado.txt](backup-20261223/huella-volumen-restaurado.txt). El dump descifrado se borró al terminar la restauración.
- La copia de prueba se armó a partir de ese volumen, montado en solo lectura. Antes de migrar era idéntica byte a byte, y sus consultas dan lo mismo que las de la restauración.
- Script: se generó desde el commit `58aaf40` después de compilar de nuevo. Tiene el mismo SHA-256 que `script-aplicado.sql` y se aplicó sin errores.

**Diferencias con el backup del 18/12** (`filas-copia-20261218.txt` contra `antes-filas.txt`)

Solo hay altas, todas del 21/12:
- el caso 31, de tipo REAJUSTE (no es SENTENCIA JUDICIAL) y activo;
- el judicial 26, principal, activo y sin envíos;
- el vínculo del caso 31 con el cliente 574, que ya existía;
- el vínculo del caso 31 con el judicial 26.

Ninguna fila que ya existía cambió. Los envíos, sus seguimientos, sus entradas, sus avisos y sus vínculos son idénticos a los del 18/12.

**Después de migrar**
- **Huellas:** solo cambia la fila de migraciones aplicadas, que pasa de 29 a 30. No se crearon seguimientos ni avisos: siguen siendo 4 seguimientos y 8 avisos.
- **Envíos, detalle por fila y filas de casos y judiciales:** sin cambios. Se conservan las fechas de envío, los retiros, los seguimientos cancelados (estado 5), las fechas de Agenda y los avisos (1, 1 y 4). También el caso 31, el judicial 26 y sus vínculos.
- **Asignación** (`despues-nuevas.txt` y `despues-asignacion.txt`): igual que con el backup del 18/12. El envío 1 queda en el caso 30, el envío 2 en el caso 1 y el envío 3 en el caso 26, todos con «Plazo no registrado», sin clave y sin anulación. No hay envíos sin caso ni con un caso no vinculado a su judicial. El tipo 10 queda con código `SENTENCIA_JUDICIAL`.
- **Registros huérfanos:** ninguno, ni antes ni después (`antes-huerfanos.txt` y `despues-huerfanos.txt`).

## Cuándo repetir

Hay que repetir la verificación sobre una copia limpia si cambia la migración: sus archivos, el snapshot del modelo o el script generado. Si solo cambia la compatibilidad de API, como el ajuste de las rutas anteriores en [cobro-rutas-anteriores.md](../../../cobro-rutas-anteriores.md), no hace falta. Para confirmarlo, alcanza con comparar el SHA-256 del script generado con el que figura arriba.
