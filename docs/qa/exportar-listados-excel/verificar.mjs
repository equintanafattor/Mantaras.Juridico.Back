import { execFileSync } from "node:child_process";
import { randomUUID } from "node:crypto";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { readFile } from "node:fs/promises";

const ExcelJS = createRequire(import.meta.url)(process.env.QA_EXCELJS ?? "exceljs");
const url = "http://localhost:5099";
const origen = "http://localhost:3000";
const marca = "QAEXCEL" + Date.now().toString(36).toUpperCase();
const credenciales = JSON.parse((await readFile(process.env.QA_LOGIN_FILE, "utf8")).replace(/^\uFEFF/, ""));
const cabeceras = { "Content-Type": "application/json", Origin: origen };

async function pedir(ruta, { method = "GET", body, status = 200, sesion = true } = {}) {
  const response = await fetch(url + ruta, {
    method, body: JSON.stringify(body), headers: sesion ? cabeceras : { Origin: origen },
  });
  assert.equal(response.status, status, method + " " + ruta + (response.status === status ? "" : ` ${await response.text()}`));
  return response;
}

const json = async (ruta, opciones) => (await pedir(ruta, opciones)).json();
const alta = (ruta, body) => json(ruta, { method: "POST", body, status: 201 });
const login = await json("/api/auth/login", { method: "POST", body: credenciales });
cabeceras.Authorization = "Bearer " + login.accessToken;
const verificar = (nombre) => console.log("OK", nombre);

const clientes = [];
for (let i = 0; i < 23; i++) {
  const dni = "0" + String(Date.now()).slice(-5) + String(i).padStart(2, "0");
  clientes.push(await alta("/api/clientes", {
    apellido: marca, nombre: i === 0 ? "=Álvaro" : "Érica " + i,
    dni, telefono: "01100001234", claveSeguridadSocial: "NO_EXPORTAR_SECRETO",
  }));
}
await pedir("/api/clientes/" + clientes[22].clienteId, { method: "DELETE", status: 204 });

const casos = [];
for (let i = 0; i < 22; i++) {
  casos.push(await alta("/api/casos", {
    titulo: "=Casó " + marca + " " + i, faseInterna: "Preadministrativa",
    numeroExpedienteAnses: "000431" + i, numeroBeneficio: "000019" + i,
    clientes: [{ clienteId: clientes[i].clienteId, tipoParticipacion: "Titular", esPrincipal: true }],
  }));
}
await pedir("/api/casos/" + casos[21].casoId, { method: "DELETE", status: 204 });

const judiciales = [];
for (let i = 0; i < 22; i++) {
  const body = {
    casoIds: i === 0 ? [casos[0].casoId, casos[1].casoId] : [casos[Math.min(i, 20)].casoId],
    tipoExpediente: i === 1 || i === 21 ? "Incidente" : "Principal",
    expedientePadreId: i === 1 ? judiciales[0].expedienteId : i === 21 ? judiciales[20].expedienteId : null,
    numeroExpediente: "000226" + i, caratula: "=Carátula " + marca + " " + i,
    fechaInicio: "2025-02-03",
  };
  const judicial = await alta("/api/expedientes", body);
  judiciales.push(await json("/api/expedientes/" + judicial.expedienteId, {
    method: "PUT", body: { ...body, envioCobro: { tipoDocumento: "Cedula", fechaEnvio: "2025-02-03" } },
  }));
}
const sql = process.env.QA_PSQL && (comando => execFileSync(process.env.QA_PSQL, [
  "-h", "127.0.0.1", "-p", "55449", "-U", "postgres", "-d", "qa_exportar_listados",
  "-v", "ON_ERROR_STOP=1", "-q", "-c", comando,
]));
if (sql) {
  const id = Number(judiciales[0].envioCobro.entradaAgendaId);
  assert.ok(Number.isSafeInteger(id) && id > 0);
  sql(`UPDATE "EntradasAgenda" SET "FechaVencimiento" = NULL, "HoraVencimiento" = NULL WHERE "EntradaAgendaId" = ${id}`);
}
const retirado = judiciales[1].expedienteId;
await pedir("/api/expedientes/" + retirado + "/quitar-de-cobro", { method: "PATCH" });
await pedir("/api/expedientes/" + judiciales[21].expedienteId, { method: "DELETE", status: 204 });

async function listado(ruta, filtros) {
  const parametros = new URLSearchParams(filtros);
  parametros.set("pageSize", "5");
  const filas = [];
  let page = 1;
  for (;;) {
    parametros.set("page", String(page++));
    const lista = await json(ruta + "?" + parametros);
    filas.push(...lista.items);
    if (!lista.hasNextPage) {
      assert.equal(filas.length, lista.totalItems);
      return filas;
    }
  }
}

const fecha = valor => valor ? new Date(valor + "T00:00:00Z") : null;
const vacio = valor => valor === "" || valor === undefined ? null : valor;
const exportar = async (ruta, nombre, filtros, columna, proyectar, minimo = 0) => {
  const params = new URLSearchParams({ ...filtros, page: "3", pageSize: "1" });
  const response = await pedir(ruta + "/exportar?" + params);
  assert.equal(response.headers.get("content-type"), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
  assert.match(response.headers.get("content-disposition"), new RegExp(nombre + "-\\d{4}-\\d{2}-\\d{2}\\.xlsx"));
  assert.match(response.headers.get("access-control-expose-headers"), /Content-Disposition/i);
  assert.equal(response.headers.get("access-control-allow-origin"), origen);
  const libro = new ExcelJS.Workbook();
  await libro.xlsx.load(Buffer.from(await response.arrayBuffer()));
  const hoja = libro.worksheets[0];
  assert.equal(libro.worksheets.length, 1);
  assert.equal(hoja.views[0].state, "frozen");
  assert.equal(hoja.views[0].ySplit, 1);
  assert.ok(hoja.autoFilter);
  assert.equal(hoja.getCell("A1").value, columna);
  const consulta = await listado(ruta, filtros);
  assert.ok(consulta.length >= minimo);
  assert.equal(hoja.rowCount, consulta.length + 1);
  const filas = consulta.map((item, i) => {
    const fila = hoja.getRow(i + 2);
    const esperado = proyectar(item);
    assert.deepEqual(esperado.map((_, j) => vacio(fila.getCell(j + 1).value)), esperado.map(vacio));
    fila.eachCell(celda => {
      assert.notEqual(celda.type, ExcelJS.ValueType.Formula);
      assert.doesNotMatch(String(celda.value), /NO_EXPORTAR_SECRETO|accessToken/);
    });
    return fila;
  });
  verificar(ruta + " · " + consulta.length + " filas, estructura, orden y valores");
  return { consulta, filas, hoja };
};

const definiciones = [
  ["/api/clientes", "clientes", "Cliente", x => [x.nombreCompleto, x.dni, x.cuil, x.telefono]],
  ["/api/casos", "expedientes-administrativos", "Expediente administrativo",
    x => [x.titulo, x.clientes.find(c => c.esPrincipal)?.nombreCompleto, x.numeroExpedienteAnses, x.numeroBeneficio]],
  ["/api/expedientes", "expedientes-judiciales", "Carátula",
    x => [x.caratula, x.numeroExpediente, x.juzgadoNombre, x.tipoExpediente, x.estadoLegal, fecha(x.fechaInicio)]],
  ["/api/expedientes/cobro", "expedientes-de-cobro", "Clientes", x => {
    const e = x.envioCobro;
    return [x.clientes.map(c => c.nombreCompleto).join("; "), x.clientes.find(c => c.clienteId === x.clientePrincipalId)?.nombreCompleto,
      x.caratula, x.numeroExpediente, "Cédula", fecha(e.fechaEnvio), fecha(e.fechaVencimiento),
      e.fechaVencimiento ? null : fecha(e.fechaSeguimiento), e.estadoSeguimiento, x.activo ? "Activo" : "Inactivo", e.retirado ? "Sí" : "No"];
  }],
];

for (const [ruta, nombre, columna, proyectar] of definiciones) {
  await pedir(ruta + "/exportar", { sesion: false, status: 401 });
  await exportar(ruta, nombre, {}, columna, proyectar, 20);
  await exportar(ruta, nombre, { busqueda: marca, soloActivos: "false" }, columna, proyectar, 20);
  const vacio = await exportar(ruta, nombre, { busqueda: marca + "INEXISTENTE" }, columna, proyectar);
  assert.equal(vacio.consulta.length, 0);
}

const [ruta, nombre, columna, proyectar] = definiciones[3];
const exportacion = await exportar(ruta, nombre, {
  busqueda: marca, soloActivos: "false", incluirRetirados: "true",
}, columna, proyectar, 22);
assert.equal(exportacion.consulta.length, 22);
const indiceAmbiguo = exportacion.consulta.findIndex(x => x.expedienteId === judiciales[0].expedienteId);
assert.equal(exportacion.consulta[indiceAmbiguo].clientes.length, 2);
assert.equal(exportacion.filas[indiceAmbiguo].getCell(2).value, null);
const indiceRetirado = exportacion.consulta.findIndex(x => x.expedienteId === retirado);
assert.ok(exportacion.filas[indiceRetirado].getCell(12).value instanceof Date);
assert.ok(exportacion.filas[indiceRetirado].getCell(13).value);
assert.ok(exportacion.consulta.some(x => !x.activo));

const vencidos = await exportar(ruta, nombre, { busqueda: marca, seguimientoVencido: "true", incluirRetirados: "true" }, columna, proyectar);
assert.ok(vencidos.consulta.every(x => x.envioCobro.seguimientoVencido && !x.envioCobro.retirado));
const [rutaCasos, nCasos, cCasos, pCasos] = definiciones[1];
await exportar(rutaCasos, nCasos, { busqueda: marca, faseInterna: "Preadministrativa" }, cCasos, pCasos, 21);
const [rutaJud, nJud, cJud, pJud] = definiciones[2];
await exportar(rutaJud, nJud, { busqueda: marca, casoId: String(casos[0].casoId) }, cJud, pJud, 1);
await pedir(ruta + "/exportar?incluirRetirados=abc", { status: 400 });
verificar("Permisos, filtros específicos, XLSX vacío, texto literal, fechas y CORS");

if (sql) {
  assert.equal(exportacion.filas[indiceAmbiguo].getCell(7).value, null);
  assert.ok(exportacion.filas[indiceAmbiguo].getCell(8).value instanceof Date);
  const prefijo = marca + "LIMITE";
  sql(`INSERT INTO "Clientes" ("Nombre", "Apellido", "FechaCreacion", "Activo")
       SELECT 'Prueba', '${prefijo}', now(), true FROM generate_series(1, 5001)`);
  await exportar("/api/clientes", "clientes", { busqueda: marca + "INEXISTENTE" }, "Cliente", () => []);
  const error = await json("/api/clientes/exportar?busqueda=" + prefijo, { status: 400 });
  assert.equal(error.errors[0].code, "Exportacion.LimiteSuperado");
  verificar("Respaldo separado del vencimiento y exceso de 5000 filas sin descarga parcial");
}

const usuario = { email: marca + "@example.test", password: randomUUID() + "Qa1!" };
await alta("/api/usuarios", { ...usuario, nombre: "Usuario de QA", rol: "Usuario" });
const loginUsuario = await json("/api/auth/login", { method: "POST", body: usuario });
cabeceras.Authorization = "Bearer " + loginUsuario.accessToken;
for (const [ruta, nombre, columna, proyectar] of definiciones) {
  await exportar(ruta, nombre, { busqueda: marca + "INEXISTENTE" }, columna, proyectar);
}
verificar("El rol Usuario tiene el mismo acceso de lectura que en los listados");
