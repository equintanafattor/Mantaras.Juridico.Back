// Verificación de la selección de columnas en la exportación Excel, con libros XLSX reales.
// Requiere la API en QA_URL (por defecto http://localhost:5099) conectada a una base aislada de QA,
// QA_LOGIN_FILE con las credenciales de un administrador de QA (fuera del repositorio),
// QA_EXCELJS con la ruta al paquete exceljs y, para el límite de filas, QA_DOCKER_CONTAINER
// con el contenedor PostgreSQL de esa base y QA_DB con su nombre.
// Nunca apuntar esto a producción ni a una copia de producción: crea datos de prueba.
import { execFileSync } from "node:child_process";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { readFile } from "node:fs/promises";

const ExcelJS = createRequire(import.meta.url)(process.env.QA_EXCELJS ?? "exceljs");
const url = process.env.QA_URL ?? "http://localhost:5099";
const origen = "http://localhost:3000";
const marca = "QACOL" + Date.now().toString(36).toUpperCase();
const SECRETO = "NO_EXPORTAR_SECRETO_" + marca;
const credenciales = JSON.parse((await readFile(process.env.QA_LOGIN_FILE, "utf8")).replace(/^\uFEFF/, ""));
let token;
let libros = 0;
const verificar = nombre => console.log("OK", nombre);

async function pedir(ruta, { method = "GET", body, status = 200, sesion = true, bearer } = {}) {
  const headers = { Origin: origen, ...(body ? { "Content-Type": "application/json" } : {}) };
  if (sesion) headers.Authorization = "Bearer " + (bearer ?? token);
  const response = await fetch(url + ruta, { method, body: body && JSON.stringify(body), headers });
  if (response.status !== status) assert.fail(`${method} ${ruta}: ${response.status} ${await response.text()}`);
  return response;
}
const json = async (ruta, opciones) => (await pedir(ruta, opciones)).json();
const alta = (ruta, body) => json(ruta, { method: "POST", body, status: 201 });
token = (await json("/api/auth/login", { method: "POST", body: credenciales, sesion: false })).accessToken;

// ---------- Datos de prueba ----------
const hoy = new Date(Date.now() - 3 * 3600_000).toISOString().slice(0, 10);
const tipos = await json("/api/tipos-expediente-administrativo");
const tipoAdm = (Array.isArray(tipos) ? tipos : tipos.items ?? [])[0];
const clientes = [];
for (let i = 0; i < 4; i++) {
  clientes.push(await alta("/api/clientes", {
    apellido: marca, nombre: i === 0 ? "=SUMA(1;2)" : i === 1 ? "+Érica" : "Ñandú " + i,
    dni: "0" + String(Date.now()).slice(-6) + i, cuil: "20-0" + String(Date.now()).slice(-6) + i + "-3",
    claveSeguridadSocial: SECRETO, fechaNacimiento: "1950-03-0" + (i + 1),
    telefono: "011" + i, celular: i === 2 ? null : "-15" + i, email: `qa${i}@qa.invalid`,
    domicilio: "@Calle " + i, localidad: "Localidad " + i, provincia: "Provincia " + i,
    derivadoPor: i === 0 ? "Derivante QA" : null, derivadoPorTelefono: i === 0 ? "0221" : null,
    derivadoPorEmail: i === 0 ? "deriva@qa.invalid" : null,
  }));
}
await pedir("/api/clientes/" + clientes[3].clienteId, { method: "DELETE", status: 204 });

const caso = (i, cs, extra = {}) => alta("/api/casos", {
  titulo: (i === 0 ? "=" : "") + "Adm " + marca + " " + i, faseInterna: "Preadministrativa",
  tipoTramite: "Trámite " + i, numeroExpedienteAnses: "000" + i, numeroBeneficio: i === 2 ? null : "00B" + i,
  tipoExpedienteAdministrativoId: tipoAdm?.tipoExpedienteAdministrativoId ?? null, clientes: cs, ...extra,
});
const casos = [
  await caso(0, [
    { clienteId: clientes[0].clienteId, tipoParticipacion: "Titular", esPrincipal: true },
    { clienteId: clientes[1].clienteId, tipoParticipacion: "Conyuge", esPrincipal: false }]),
  await caso(1, [{ clienteId: clientes[1].clienteId, tipoParticipacion: "Heredero", esPrincipal: true }]),
  await caso(2, [{ clienteId: clientes[2].clienteId, tipoParticipacion: "Otro", esPrincipal: true }]),
  await caso(3, [{ clienteId: clientes[1].clienteId, tipoParticipacion: "Titular", esPrincipal: true }]),
  await caso(4, [{ clienteId: clientes[2].clienteId, tipoParticipacion: "Continuador", esPrincipal: true }]),
];
const judicial = async (i, casoIds, envio) => {
  const body = { casoIds, tipoExpediente: "Principal", expedientePadreId: null, numeroExpediente: "0J" + i,
    caratula: "=Carátula " + marca + " " + i, fechaInicio: "2025-02-0" + (i + 1), tipoTramite: "TJ " + i };
  const creado = await alta("/api/expedientes", body);
  if (envio) await json("/api/expedientes/" + creado.expedienteId, {
    method: "PUT", body: { ...body, envioCobro: { tipoDocumento: "Cedula", fechaEnvio: hoy } } });
  return creado;
};
const compartido = await judicial(0, [casos[0].casoId, casos[1].casoId], true); // en cobro
const retirado = await judicial(1, [casos[3].casoId], true);
await pedir("/api/expedientes/" + retirado.expedienteId + "/quitar-de-cobro", { method: "PATCH" });
const sinEnvio = await judicial(2, [casos[2].casoId], false);
const baja = await judicial(3, [casos[4].casoId], true);
await pedir("/api/expedientes/" + baja.expedienteId, { method: "DELETE", status: 204 });
verificar("datos de prueba " + marca);

// ---------- Proyecciones esperadas, según el contrato ----------
const argentina = iso => new Date(Date.parse(iso) - 3 * 3600_000);
const soloFecha = s => s ? new Date(s.slice(0, 10) + "T00:00:00Z") : null;
const unir = v => (v.length ? v.join("; ") : null);
const estado = a => (a ? "Activo" : "Inactivo");
const participacion = { Titular: "Titular", Conyuge: "Cónyuge", Continuador: "Continuador", Heredero: "Heredero", Otro: "Otro" };
const principal = x => x.clientes.find(c => c.esPrincipal);
const esperado = {
  clientes: {
    cliente: x => x.nombreCompleto, dni: x => x.dni, cuil: x => x.cuil, fechaNacimiento: x => soloFecha(x.fechaNacimiento),
    telefono: x => x.telefono, celular: x => x.celular, email: x => x.email, domicilio: x => x.domicilio,
    localidad: x => x.localidad, provincia: x => x.provincia, derivadoPor: x => x.derivadoPor,
    derivadoPorTelefono: x => x.derivadoPorTelefono, derivadoPorEmail: x => x.derivadoPorEmail,
    fechaAlta: x => soloFecha(argentina(x.fechaCreacion).toISOString()), estado: x => estado(x.activo),
  },
  casos: {
    expedienteAdministrativo: x => x.titulo, clientePrincipal: x => principal(x)?.nombreCompleto,
    dniPrincipal: x => principal(x)?.dni, cuilPrincipal: x => principal(x)?.cuil,
    clientes: x => unir(x.clientes.map(c => `${c.nombreCompleto} (${participacion[c.tipoParticipacion]})`)),
    numeroExpedienteAnses: x => x.numeroExpedienteAnses, numeroBeneficio: x => x.numeroBeneficio,
    tipoExpediente: x => x.tipoExpedienteAdministrativoNombre, tipoBeneficio: x => x.tipoBeneficioNombre,
    tipoTramite: x => x.tipoTramite, fase: x => x.faseInterna, fechaAlta: x => argentina(x.fechaCreacion),
    fechaModificacion: x => x.fechaModificacion && argentina(x.fechaModificacion), estado: x => estado(x.activo),
  },
  expedientes: {
    caratula: x => x.caratula, numeroExpediente: x => x.numeroExpediente, juzgado: x => x.juzgadoNombre,
    tipo: x => x.tipoExpediente, estadoLegal: x => x.estadoLegal, fechaInicio: x => soloFecha(x.fechaInicio),
    tipoTramite: x => x.tipoTramite, clientes: x => unir(x.clientes.map(c => c.nombreCompleto)),
    clientePrincipal: x => x.clientes.find(c => c.clienteId === x.clientePrincipalId)?.nombreCompleto,
    administrativos: x => unir(x.casos.map(c => c.titulo)),
    numeroBeneficio: x => unir([...new Set(x.casos.map(c => c.numeroBeneficio).filter(Boolean))]),
    enCobro: x => (x.envioCobro && !x.envioCobro.retirado ? "Sí" : "No"),
    fechaAlta: x => argentina(x.fechaCreacion),
    fechaModificacion: x => x.fechaModificacion && argentina(x.fechaModificacion), estado: x => estado(x.activo),
  },
};
const clavesFront = {
  clientes: ["cliente", "dni", "cuil", "fechaNacimiento", "telefono", "celular", "email", "domicilio", "localidad",
    "provincia", "derivadoPor", "derivadoPorTelefono", "derivadoPorEmail", "fechaAlta", "estado"],
  casos: ["expedienteAdministrativo", "clientePrincipal", "dniPrincipal", "cuilPrincipal", "clientes",
    "numeroExpedienteAnses", "numeroBeneficio", "tipoExpediente", "tipoBeneficio", "tipoTramite", "fase",
    "fechaAlta", "fechaModificacion", "estado"],
  expedientes: ["caratula", "numeroExpediente", "juzgado", "tipo", "estadoLegal", "fechaInicio", "tipoTramite",
    "clientes", "clientePrincipal", "administrativos", "numeroBeneficio", "enCobro", "fechaAlta",
    "fechaModificacion", "estado"],
};
// Archivo anterior a la selección (commit 9d62dad): debe salir igual sin `columnas`.
const encabezadosAnteriores = {
  clientes: ["Cliente", "DNI", "CUIL", "Teléfono", "Celular", "Correo electrónico", "Estado"],
  casos: ["Expediente administrativo", "Cliente principal", "N.º expediente ANSES", "N.º beneficio",
    "Tipo de expediente", "Tipo de beneficio", "Fase", "Estado"],
  expedientes: ["Carátula", "N.º expediente", "Juzgado", "Tipo", "Estado legal", "Fecha de inicio", "Estado"],
};
const prefijo = { clientes: "clientes", casos: "expedientes-administrativos", expedientes: "expedientes-judiciales" };

async function listado(recurso, filtros) {
  const p = new URLSearchParams(filtros);
  p.set("pageSize", "50");
  const filas = [];
  for (let page = 1; ; page++) {
    p.set("page", String(page));
    const lista = await json(`/api/${recurso}?${p}`);
    filas.push(...lista.items);
    if (!lista.hasNextPage) return filas;
  }
}

const igual = (real, esperadoValor, contexto) => {
  const v = real === undefined || real === "" ? null : real;
  const e = esperadoValor === undefined || esperadoValor === "" ? null : esperadoValor;
  if (e instanceof Date) {
    assert.ok(v instanceof Date, `${contexto}: se esperaba fecha y llegó ${v}`);
    assert.ok(Math.abs(v - e) < 1000, `${contexto}: ${v.toISOString()} ≠ ${e.toISOString()}`);
  } else assert.equal(v, e, contexto);
};

async function libro(response) {
  const wb = new ExcelJS.Workbook();
  await wb.xlsx.load(Buffer.from(await response.arrayBuffer()));
  libros++;
  const hoja = wb.worksheets[0];
  assert.equal(wb.worksheets.length, 1);
  assert.equal(hoja.views[0].state, "frozen");
  assert.ok(hoja.autoFilter);
  hoja.eachRow(fila => fila.eachCell(celda => {
    assert.notEqual(celda.type, ExcelJS.ValueType.Formula, "celda con fórmula");
    assert.ok(!String(celda.value).includes(SECRETO), "secreto exportado");
  }));
  return hoja;
}

async function exportar(recurso, filtros, columnas, { bearer } = {}) {
  const p = new URLSearchParams({ ...filtros, page: "2", pageSize: "1" });
  for (const c of columnas ?? []) p.append("columnas", c);
  const response = await pedir(`/api/${recurso}/exportar?${p}`, { bearer });
  assert.equal(response.headers.get("content-type"), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
  assert.match(response.headers.get("content-disposition"), new RegExp(prefijo[recurso] + "-\\d{4}-\\d{2}-\\d{2}\\.xlsx"));
  assert.match(response.headers.get("access-control-expose-headers"), /X-Exportacion-Columnas/i);
  return { hoja: await libro(response), aplicadas: response.headers.get("x-exportacion-columnas").split(",") };
}

async function comprobar(recurso, filtros, columnas, nombre, opciones) {
  const catalogo = await json(`/api/${recurso}/exportar/columnas`);
  const { hoja, aplicadas } = await exportar(recurso, filtros, columnas, opciones);
  const pedidas = columnas === undefined ? catalogo.filter(c => c.predeterminada).map(c => c.clave)
    : catalogo.map(c => c.clave).filter(c => columnas.includes(c));
  assert.deepEqual(aplicadas, pedidas, nombre + ": encabezado X-Exportacion-Columnas");
  const encabezados = hoja.getRow(1).values.slice(1);
  assert.deepEqual(encabezados, pedidas.map(c => catalogo.find(x => x.clave === c).encabezado), nombre + ": encabezados");
  const items = await listado(recurso, filtros);
  assert.equal(hoja.rowCount, items.length + 1, nombre + ": filas");
  items.forEach((item, i) => pedidas.forEach((clave, j) =>
    igual(hoja.getRow(i + 2).getCell(j + 1).value, esperado[recurso][clave](item), `${nombre} fila ${i + 2} ${clave}`)));
  verificar(`${nombre} · ${items.length} filas × ${pedidas.length} columnas`);
  return { hoja, items };
}

// ---------- Catálogos ----------
for (const recurso of Object.keys(clavesFront)) {
  await pedir(`/api/${recurso}/exportar/columnas`, { sesion: false, status: 401 });
  const catalogo = await json(`/api/${recurso}/exportar/columnas`);
  assert.deepEqual(catalogo.map(c => c.clave), clavesFront[recurso], recurso + ": claves = frontend");
  assert.deepEqual(catalogo.filter(c => c.predeterminada).map(c => c.encabezado), encabezadosAnteriores[recurso]);
  assert.ok(!JSON.stringify(catalogo).match(/clave ?seguridad|password|contrase|token/i));
  verificar(`catálogo ${recurso}: ${catalogo.length} columnas, ${encabezadosAnteriores[recurso].length} predeterminadas`);
}

// ---------- Exportaciones ----------
const filtro = { busqueda: marca, soloActivos: "false" };
for (const recurso of Object.keys(clavesFront)) {
  const anterior = await comprobar(recurso, filtro, undefined, `${recurso} sin columnas (archivo anterior)`);
  assert.deepEqual(anterior.hoja.getRow(1).values.slice(1), encabezadosAnteriores[recurso]);
  const todas = [...clavesFront[recurso]].reverse();
  await comprobar(recurso, filtro, [...todas, todas[0], " " + todas[1] + " "], `${recurso} todas (desordenadas, duplicadas, con espacios)`);
  await comprobar(recurso, filtro, ["estado", clavesFront[recurso][2]], `${recurso} dos columnas`);
  await comprobar(recurso, filtro, ["estado", ""], `${recurso} vacío ignorado junto a una válida`);
  await comprobar(recurso, { busqueda: marca }, clavesFront[recurso].slice(0, 4), `${recurso} solo activos`);

  for (const [consulta, codigo] of [
    ["columnas=noExiste", "Exportacion.ColumnaDesconocida"],
    ["columnas=estado&columnas=noExiste", "Exportacion.ColumnaDesconocida"],
    ["columnas=" + encodeURIComponent(clavesFront[recurso][0].toUpperCase()), "Exportacion.ColumnaDesconocida"],
    ["columnas=" + encodeURIComponent(clavesFront[recurso].slice(0, 2).join(",")), "Exportacion.ColumnaDesconocida"],
    ["columnas=", "Exportacion.SinColumnas"],
    ["columnas", "Exportacion.SinColumnas"],
    ["columnas=%20&columnas=", "Exportacion.SinColumnas"],
  ]) {
    const r = await json(`/api/${recurso}/exportar?busqueda=${marca}&${consulta}`, { status: 400 });
    assert.equal(r.errors[0].code, codigo, consulta);
    if (codigo.endsWith("Desconocida")) assert.match(r.errors[0].message, /noExiste|[A-Z]{3}|,/);
  }
  await pedir(`/api/${recurso}/exportar?columnas=estado`, { sesion: false, status: 401 });
  verificar(`${recurso}: 400 para desconocidas y selección vacía, 401 sin sesión`);
}

// Valores puntuales que el contrato fija.
{
  const { hoja, items } = await comprobar("expedientes", filtro,
    ["caratula", "clientes", "clientePrincipal", "administrativos", "numeroBeneficio", "enCobro", "estado"], "judiciales ampliados");
  const fila = id => hoja.getRow(items.findIndex(x => x.expedienteId === id) + 2).values.slice(1);
  assert.equal(fila(compartido.expedienteId)[5], "Sí");
  assert.equal(fila(retirado.expedienteId)[5], "No");
  assert.equal(fila(sinEnvio.expedienteId)[5], "No");
  assert.equal(fila(baja.expedienteId)[6], "Inactivo");
  assert.match(fila(compartido.expedienteId)[3], /; /);
  assert.ok(String(fila(compartido.expedienteId)[0]).startsWith("="));
  verificar("judiciales: En cobro (Sí/No/retirado), compartido con dos administrativos, texto con '=' sin fórmula");
}

// Cobro conserva su archivo y rechaza la selección.
{
  const r = await json(`/api/expedientes/cobro/exportar?columnas=caratula`, { status: 400 });
  assert.equal(r.errors[0].code, "Exportacion.SeleccionNoDisponible");
  const response = await pedir(`/api/expedientes/cobro/exportar?busqueda=${marca}&incluirRetirados=true&soloActivos=false`);
  const hoja = await libro(response);
  assert.equal(response.headers.get("x-exportacion-columnas"), null);
  assert.deepEqual(hoja.getRow(1).values.slice(1), ["Clientes", "Cliente principal", "Carátula", "N.º expediente",
    "Documento", "Fecha de envío", "Vencimiento", "Fecha en Agenda (referencia)", "Estado del seguimiento",
    "Estado del judicial", "Retirado de cobro", "Fecha de retiro", "Retirado por"]);
  assert.equal(hoja.rowCount, 1 + 3);
  verificar("cobro: archivo fijo sin cambios, selección rechazada con 400");
}

// Rol Usuario (no administrador): mismas exportaciones.
{
  const email = `usuario-${marca.toLowerCase()}@qa.invalid`;
  const password = "Qa!" + marca + "x9a";
  await alta("/api/usuarios", { nombre: "QA Usuario", email, password, rol: "Usuario" });
  const bearer = (await json("/api/auth/login", { method: "POST", body: { email, password }, sesion: false })).accessToken;
  await comprobar("clientes", filtro, ["cliente", "fechaNacimiento", "domicilio"], "rol Usuario clientes", { bearer });
  await comprobar("casos", filtro, ["clientes"], "rol Usuario administrativos", { bearer });
}

// Límite de 5000 filas con selección.
if (process.env.QA_DOCKER_CONTAINER) {
  const lim = marca + "LIM";
  execFileSync("docker", ["exec", process.env.QA_DOCKER_CONTAINER, "psql", "-U", "postgres", "-d", process.env.QA_DB,
    "-v", "ON_ERROR_STOP=1", "-q", "-c",
    `INSERT INTO "Clientes" ("Nombre","Apellido","FechaCreacion","Activo") SELECT 'N'||g, '${lim}', now(), true FROM generate_series(1,5001) g`]);
  const r = await json(`/api/clientes/exportar?busqueda=${lim}&columnas=cliente`, { status: 400 });
  assert.equal(r.errors[0].code, "Exportacion.LimiteSuperado");
  execFileSync("docker", ["exec", process.env.QA_DOCKER_CONTAINER, "psql", "-U", "postgres", "-d", process.env.QA_DB,
    "-q", "-c", `DELETE FROM "Clientes" WHERE "Apellido" = '${lim}' AND ctid IN (SELECT ctid FROM "Clientes" WHERE "Apellido" = '${lim}' LIMIT 1)`]);
  const { hoja } = await exportar("clientes", { busqueda: lim }, ["cliente", "estado"]);
  assert.equal(hoja.rowCount, 5001);
  execFileSync("docker", ["exec", process.env.QA_DOCKER_CONTAINER, "psql", "-U", "postgres", "-d", process.env.QA_DB,
    "-q", "-c", `DELETE FROM "Clientes" WHERE "Apellido" = '${lim}'`]);
  verificar("límite: 5001 filas → 400 con selección; 5000 filas → libro completo");
}

console.log(`\nTodo correcto: ${libros} libros XLSX leídos (${marca}).`);
