# Exportación Excel de listados

Todos los endpoints requieren la misma sesión que los listados. Enviar los filtros vigentes de la pantalla, incluida la búsqueda. `page` y `pageSize` no cambian el alcance de la exportación. Se usa la consulta y el orden del listado.

| GET | Parámetros de filtro | Nombre de archivo |
| --- | --- | --- |
| `/api/clientes/exportar` | `busqueda`, `soloActivos` | `clientes-AAAA-MM-DD.xlsx` |
| `/api/casos/exportar` | `busqueda`, `faseInterna`, `soloActivos` | `expedientes-administrativos-AAAA-MM-DD.xlsx` |
| `/api/expedientes/exportar` | `busqueda`, `casoId`, `juzgadoId`, `soloActivos` | `expedientes-judiciales-AAAA-MM-DD.xlsx` |
| `/api/expedientes/cobro/exportar` | `busqueda`, `soloActivos`, `seguimientoVencido`, `incluirRetirados` | `expedientes-de-cobro-AAAA-MM-DD.xlsx` |

`soloActivos` vale `true` por defecto. `incluirRetirados` vale `false` por defecto. Los demás filtros conservan el comportamiento del listado. La fecha del nombre se calcula en Buenos Aires.

## Columnas en orden

Estas son las columnas predeterminadas, las que salen sin el parámetro `columnas`. La selección de columnas de Clientes, Administrativos y Judiciales está en [brief-front-excel-columnas.md](brief-front-excel-columnas.md).

- **Clientes** — Cliente, DNI, CUIL, Teléfono, Celular, Correo electrónico, Estado.
- **Administrativos** — Expediente administrativo, Cliente principal, N.º expediente ANSES, N.º beneficio, Tipo de expediente, Tipo de beneficio, Fase, Estado.
- **Judiciales** — Carátula, N.º expediente, Juzgado, Tipo, Estado legal, Fecha de inicio, Estado.
- **Cobro** — Clientes, Cliente principal, Carátula, N.º expediente, Documento, Fecha de envío, Vencimiento, Fecha en Agenda (referencia), Estado del seguimiento, Estado del judicial, Retirado de cobro, Fecha de retiro, Retirado por.

Cobro tiene una fila por judicial. La columna Clientes separa los nombres con punto y coma y el principal se toma del resultado del listado. Cuando falta el vencimiento, queda vacío y la fecha de respaldo se escribe en la columna de referencia. Fecha de retiro usa hora argentina. Los listados seleccionados no muestran montos. Las columnas incluyen únicamente los datos indicados arriba.

## Descarga y errores

Con `200`, el tipo es `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` y `Content-Disposition` contiene el nombre. CORS expone este encabezado a los orígenes autorizados existentes. Con una respuesta exitosa, leer el cuerpo como blob y usar preferentemente `filename*` o, en su defecto, `filename`. Con cero filas se devuelve el libro con encabezados. Las hojas tienen primera fila fija y autofiltro.

Con `400`, mostrar el mensaje de validación habitual o `errors[].message`. `Exportacion.LimiteSuperado` señala más de 5000 filas y `Exportacion.CeldaDemasiadoLarga` indica una celda que excede el máximo de Excel. En ambos casos corresponde acotar la consulta. El límite acota las entidades cargadas y el tamaño del archivo generado antes de enviar la respuesta. Con `401`, aplicar el flujo habitual de sesión. La respuesta se comprueba antes de tratar el cuerpo como archivo.

## Verificación en base aislada

El backend compiló sin advertencias ni errores y pasaron los 214 tests de la solución con PostgreSQL.

Se leyeron 21 libros devueltos por la API real con ExcelJS. Se compararon con el listado paginado en bloques de cinco, incluyendo búsquedas, filtros combinados, roles Administrador y Usuario, respuestas 401 sin sesión y libros sin datos. Las descargas pidieron página 3 de tamaño 1 y conservaron todos los resultados y su orden.

Se comprobaron tildes, ceros iniciales, tipos de celda, encabezados, autofiltro, fila fija y exclusión de secretos. En Cobro se verificó un judicial con dos clientes y principal vacío, fechas de referencia separadas, inactivos, retirados y estado del seguimiento. Se comprobó el límite con 5001 clientes sintéticos y el encabezado CORS en la descarga. No hay montos en las columnas exportadas, porque no figuran en estos listados.

La prueba reproducible está en [verificar.mjs](qa/exportar-listados-excel/verificar.mjs). Requiere Node, ExcelJS, API en http://localhost:5099 conectada a una base aislada recién creada y QA_LOGIN_FILE apuntando fuera del repositorio a un JSON de credenciales de QA. QA_EXCELJS puede indicar la ruta al paquete instalado. Para probar también el caso histórico sin vencimiento y el límite con datos sintéticos, definir QA_PSQL con la ruta a psql y usar una base aislada llamada qa_exportar_listados en 127.0.0.1:55449.

~~~text
node docs/qa/exportar-listados-excel/verificar.mjs
~~~

La interfaz también se verificó con este backend recompilado en Chrome a 1440 y 390 px. Exportar más de 5000 filas mostró Exportacion.LimiteSuperado sin iniciar una descarga. Aplicar un filtro permitió descargar y abrir un XLSX con 42 resultados.
