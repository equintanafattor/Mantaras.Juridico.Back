# Cobro por administrativo v2: contrato backend ↔ front

Rama `feat/cobro-por-administrativo-v2` en los dos repos, creada desde `origin/main`. Sin commit todavía.
Este contrato reemplaza el de cobro por judicial. **El backend y el front se despliegan juntos**, porque los endpoints viejos se quitaron.

## Modelo

- Cada envío pertenece a un **administrativo** (`casoId`) y a un **judicial** (`expedienteId`). Los envíos nuevos solo se registran en administrativos de tipo **SENTENCIA JUDICIAL** que estén vinculados al judicial.
- Cada envío tiene un plazo propio: `plazoCantidad` (1 a 3650) y `tipoDias`, que vale `Corridos` o `Judiciales`. Los días judiciales son días hábiles: se saltean fines de semana y días inhábiles activos. Cada envío tiene su propia entrada de Agenda.
- Estados del envío (`estado`): `Vigente`, `Anulado` o `Retirado`.
  - `Retirado` es solo historial y viene de «Quitar de cobro», que ya no existe. No se puede anular ni reactivar.
  - Un envío `Anulado` o `Retirado` deja cerrado su seguimiento: Agenda rechaza reabrirlo o posponerlo con `Agenda.SeguimientoRetiradoDeCobro`.
- Los envíos anteriores a la migración tienen `plazo: null`. Mostrar «Plazo no registrado».
- La migración asigna cada envío existente al administrativo SENTENCIA JUDICIAL vinculado a su judicial (el de id menor). Si el judicial no tiene ninguno, lo asigna al administrativo vinculado de id menor. En la copia de producción quedan así: el judicial 10 en el caso 30, el judicial 1 en el caso 1 y el judicial 22 en el caso 26. Los tres están retirados.
- La migración del commit `58aaf40` se verificó sobre copias de los backups de producción del 18/12 y del 23/12 (`postgres-daily-20261223-134831`). En las dos se conservan los datos y los envíos 1, 2 y 3 quedan en los casos 30, 1 y 26, con «Plazo no registrado». La evidencia está en [qa/cobro-por-administrativo-v2/migracion/](qa/cobro-por-administrativo-v2/migracion/README.md).

## Endpoints (todos requieren autenticación)

| Método y ruta | Respuesta |
|---|---|
| `GET /api/cobro` | 200 `PagedResponse<AdministrativoCobroResponse>` |
| `GET /api/expedientes/{id}/administrativo-cobro/borrador` | 200 `BorradorAdministrativoCobroResponse` · 404 · 400 |
| `POST /api/expedientes/{id}/administrativo-cobro` (body `CrearCasoRequest`) | 201 `AdministrativoCobroCreadoResponse` · 400 · 404 · 409 |
| `GET /api/casos/{casoId}/envios-cobro` | 200 `EnvioCobroResponse[]`, del más reciente al más antiguo, en todos los estados · 404 |
| `POST /api/casos/{casoId}/envios-cobro` | 201 si se crea · **200 si es un reintento** con la misma clave y los mismos datos · 400 · 404 · 409 |
| `POST /api/envios-cobro/{envioCobroExpedienteId}/anular` (body opcional `{ "motivo": "..." }`, hasta 500 caracteres) | 200 `EnvioCobroResponse` (es idempotente y conserva la anulación original) · 400 · 404 |
| `GET /api/cobro/exportar/columnas` | catálogo de columnas, igual que los otros listados |
| `GET /api/cobro/exportar` | XLSX con los mismos filtros que `GET /api/cobro`, más `columnas` repetido · header `X-Exportacion-Columnas` |

**Rutas anteriores, temporales:** `GET /api/expedientes/cobro`, `GET /api/expedientes/cobro/exportar`, `PATCH /api/expedientes/{id}/quitar-de-cobro` y `PUT /api/expedientes/{id}` con `envioCobro` siguen funcionando como en el frontend publicado. El frontend nuevo **no debe usarlas**: hay que mandar `envioCobro: null` o no mandarlo. Responden con `Link: </api/cobro>; rel="successor-version"`. Las reglas de compatibilidad y el criterio para retirarlas están en [cobro-rutas-anteriores.md](cobro-rutas-anteriores.md).

### `GET /api/cobro`, parámetros

- `busqueda` busca en:
  - el administrativo: título, ANSES y beneficio;
  - sus clientes: nombre, DNI y CUIL;
  - sus judiciales y los judiciales de sus envíos: número, carátula y juzgado.
- `soloActivos`, `true` por defecto: excluye los administrativos dados de baja.
- `seguimientoVencido`:
  - `true`: solo los administrativos con algún envío vigente vencido;
  - `false`: todos los demás;
  - sin valor: todos.
- `incluirHistoricos`, `false` por defecto: si vale `true`, también muestra los envíos anulados y retirados, y los administrativos que solo tienen históricos (por ejemplo, el caso 30).
- `page` y `pageSize`.
- Orden: primero el vencimiento más próximo, o el más vencido, entre los envíos vigentes con seguimiento abierto. Al final van los que no tienen ninguno. Si hay empate, ordena por `casoId`.
- Aparecen todos los administrativos SENTENCIA JUDICIAL, aunque no tengan judicial ni envíos.

### `AdministrativoCobroResponse` (una fila por administrativo)

```jsonc
{
  "casoId": 30, "titulo": "...", "numeroExpedienteAnses": null, "numeroBeneficio": null,
  "tipoExpedienteAdministrativoId": 10, "tipoExpedienteAdministrativoNombre": "SENTENCIA JUDICIAL",
  "esSentenciaJudicial": true,           // false: administrativo de otro tipo visible solo por sus históricos
  "activo": true,
  "clientes": [ClienteExpedienteCobroResponse],   // incluye "tipoParticipacion"; nunca null
  "clientePrincipalId": 123,                     // null si no hay o es ambiguo
  "judiciales": [{
    "expedienteId": 10, "tipoExpediente": "Principal", "numeroExpediente": "...", "caratula": "...",
    "juzgadoId": 1, "juzgadoNombre": "...", "estadoLegal": "...", "activo": true,
    "vinculado": true,                   // false: ya no está vinculado pero tiene envíos de este administrativo
    "otrosCasos": [{ "casoId": 10, "titulo": "...", "tipoExpedienteAdministrativoNombre": null, "esSentenciaJudicial": false, "activo": true }],
    "envios": [EnvioCobroResponse]       // solo de este administrativo; sin incluirHistoricos, solo vigentes
  }],
  "proximoVencimiento": "2027-01-15",    // null si no hay seguimiento vigente abierto
  "tieneVencidos": false,
  "cantidadEnviosVigentes": 1
}
```

### `EnvioCobroResponse`

```jsonc
{
  "envioCobroExpedienteId": 1, "casoId": 30, "expedienteId": 10,
  "tipoDocumento": "Cedula" | "Oficio", "fechaEnvio": "2026-12-01",
  "plazo": { "cantidad": 120, "tipoDias": "Judiciales", "descripcion": "120 días judiciales" } | null,
  "estado": "Vigente" | "Anulado" | "Retirado",
  "agendaGeneracionReglaId": 5, "reglaVencimientoId": 1, "entradaAgendaId": 9,
  "fechaVencimiento": "2027-05-20" | null, "fechaSeguimiento": "2027-05-20",
  "estadoSeguimiento": "Pendiente", "diasParaSeguimiento": 148, "seguimientoVencido": false,
  "advertencias": [],
  "fechaRegistro": "...Z", "usuarioRegistro": "...",
  "retirado": false, "fechaRetiro": null, "usuarioRetiro": null,
  "anulado": false, "fechaAnulacion": null, "usuarioAnulacion": null, "motivoAnulacion": null
}
```

`descripcion` usa el singular: «1 día corrido», «1 día judicial».

### Registrar un envío: `POST /api/casos/{casoId}/envios-cobro`

```json
{ "expedienteId": 10, "tipoDocumento": "Cedula", "fechaEnvio": "2026-12-20",
  "plazoCantidad": 30, "tipoDias": "Corridos", "claveSolicitud": "uuid-generado-por-el-front" }
```

- **Validaciones (400):**
  - `fechaEnvio` no puede ser posterior a hoy;
  - `plazoCantidad` va de 1 a 3650;
  - `tipoDias` y `tipoDocumento` tienen que ser valores válidos;
  - `claveSolicitud` es obligatoria y tiene hasta 100 caracteres.
- **`claveSolicitud`:** el front genera una por formulario y la reusa si reintenta. La clave es única dentro de cada administrativo.
  - Misma clave y mismos datos: devuelve 200 con el envío ya registrado, aunque después se haya anulado.
  - Misma clave con otros datos: devuelve 409 `Cobro.ClaveSolicitudReutilizada`.
- **Errores:**
  - 404 `Cobro.AdministrativoNoEncontrado`;
  - 400 `Cobro.AdministrativoInactivo`, `Cobro.AdministrativoNoEsDeCobro`, `Cobro.JudicialNoVinculado` o `Cobro.JudicialInactivo`.

### Anular: `POST /api/envios-cobro/{id}/anular`

- Si el seguimiento está abierto, lo cancela; si ya estaba completado o cancelado, lo deja como está.
- Conserva los avisos, las fechas y la auditoría. No toca los demás envíos.
- Errores: 404 `Cobro.EnvioNoEncontrado` y 400 `Cobro.EnvioRetirado`.
- Para corregir un envío, se anula y se registra uno nuevo con una clave nueva.

### Alta del administrativo de cobro desde el judicial

1. El front pide el borrador con `GET .../administrativo-cobro/borrador`. Trae:
   - `titulo`: la carátula, recortada a 300 caracteres;
   - `faseInterna`: vacía, porque la elige el usuario y es obligatoria;
   - el tipo SENTENCIA JUDICIAL;
   - ANSES, beneficio y tipo de beneficio, solo si coinciden en todos los administrativos del judicial;
   - `clientes`: los clientes activos de los administrativos del judicial. Si no hay un principal inequívoco, ninguno viene marcado y el usuario tiene que elegirlo. Sin clientes viene `[]`;
   - `administrativoCobroExistenteId`: si ya existe un administrativo de cobro, el alta va a dar 409.
2. El front manda el formulario editado a `POST .../administrativo-cobro` como `CrearCasoRequest`, con las mismas validaciones que `POST /api/casos`.
   - El tipo se fuerza a SENTENCIA JUDICIAL. Si se manda otro tipo, da 400 `Cobro.TipoAdministrativoNoPermitido`.
   - El vínculo con el judicial se crea en la misma transacción.
   - Con 201 devuelve `{ casoId, caso: CasoResponse, expediente: ExpedienteDetalleResponse }`.
   - Si ya hay un administrativo de cobro, devuelve 409 `{ "errors": [...], "casoId": 30 }`: hay que navegar a ese caso.
   - Otros errores: 404 `Cobro.JudicialNoEncontrado`; 400 `Cobro.JudicialInactivo` o `Cobro.TipoSentenciaNoDisponible`.

### Cambios en respuestas existentes

- `ExpedienteResponse` y su detalle:
  - `enCobro` (bool): tiene algún envío vigente;
  - `envioCobro`: se mantiene por compatibilidad y trae el envío vigente más reciente, o si no hay, el último que se retiró o anuló. Un envío anulado aparece ahí con `retirado: true`, para el frontend publicado; para saber el estado real, usar `estado` o `enviosCobro[]`;
  - **`enviosCobro[]`**, solo en el detalle: todos los envíos.
- `casos[]` del judicial ahora trae `tipoExpedienteAdministrativoId`, `tipoExpedienteAdministrativoNombre` y `esSentenciaJudicial`.
- `CasoResponse` y `CasoDetalleResponse` (en `GET /api/casos`, `GET /api/casos/{id}`, el alta y la edición) traen **`esSentenciaJudicial`** (bool). Se calcula por el código del tipo, no por su nombre editable. Sirve para mostrar «Registrar envío» en la ficha del administrativo. `CrearCasoConExpedientePrincipalResponse` también lo trae.
- El texto de `Agenda.SeguimientoRetiradoDeCobro` dice «retirado o anulado»; el código no cambió.

## Excel de Cobro

- Tiene **una fila por envío**. Cada administrativo sin envíos visibles tiene una fila con las columnas del envío vacías y las carátulas y números de sus judiciales unidos con «; ».
- Columnas predeterminadas: `administrativo`, `clientes`, `clientePrincipal`, `caratula`, `numeroExpediente`, `documento`, `fechaEnvio`, `plazo` («Plazo no registrado» si es null), `vencimiento`, `fechaAgenda`, `estadoSeguimiento` y `estadoEnvio`.
- Columnas opcionales: `numeroAnses`, `numeroBeneficio`, `tipoAdministrativo`, `estadoAdministrativo`, `juzgado`, `estadoJudicial`, `otrosAdministrativos`, `diasParaSeguimiento`, `registradoEl`, `registradoPor`, `anuladoEl`, `anuladoPor`, `motivoAnulacion`, `retiradoEl` y `retiradoPor`.
- El límite de 5.000 cuenta tanto los administrativos como las filas.
- Los Excel de Clientes, Administrativos y Judiciales no cambian: la columna `enCobro` de Judiciales ahora sale de `enCobro`.
