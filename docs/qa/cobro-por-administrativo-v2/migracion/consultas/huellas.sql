-- Huellas de tablas que la migración no debe cambiar (solo identificadores y md5, sin datos personales).
\pset footer off
SELECT 'Clientes' t, count(*), md5(string_agg(x::text, '|' ORDER BY x."ClienteId")) FROM "Clientes" x
UNION ALL SELECT 'Casos', count(*), md5(string_agg(x::text, '|' ORDER BY x."CasoId")) FROM "Casos" x
UNION ALL SELECT 'Expedientes', count(*), md5(string_agg(x::text, '|' ORDER BY x."ExpedienteId")) FROM "Expedientes" x
UNION ALL SELECT 'CasosExpedientes', count(*), md5(string_agg(x::text, '|' ORDER BY x."CasoId", x."ExpedienteId")) FROM "CasosExpedientes" x
UNION ALL SELECT 'CasosClientes', count(*), md5(string_agg(x::text, '|' ORDER BY x."CasoId", x."ClienteId")) FROM "CasosClientes" x
UNION ALL SELECT 'AgendaGeneracionesReglas', count(*), md5(string_agg(x::text, '|' ORDER BY x."AgendaGeneracionReglaId")) FROM "AgendaGeneracionesReglas" x
UNION ALL SELECT 'EntradasAgenda', count(*), md5(string_agg(x::text, '|' ORDER BY x."EntradaAgendaId")) FROM "EntradasAgenda" x
UNION ALL SELECT 'RecordatoriosAgenda', count(*), md5(string_agg(x::text, '|' ORDER BY x."RecordatorioAgendaId")) FROM "RecordatoriosAgenda" x
UNION ALL SELECT 'EntradasAgendaExpedientes', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "EntradasAgendaExpedientes" x
UNION ALL SELECT 'EntradasAgendaCasos', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "EntradasAgendaCasos" x
UNION ALL SELECT 'EntradasAgendaClientes', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "EntradasAgendaClientes" x
UNION ALL SELECT 'Observaciones', count(*), md5(string_agg(x::text, '|' ORDER BY x."ObservacionId")) FROM "Observaciones" x
UNION ALL SELECT 'ReglasVencimiento', count(*), md5(string_agg(x::text, '|' ORDER BY x."ReglaVencimientoId")) FROM "ReglasVencimiento" x
UNION ALL SELECT 'HojasResumenCasos', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "HojasResumenCasos" x
UNION ALL SELECT 'DiasInhabiles', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "DiasInhabiles" x
UNION ALL SELECT 'Juzgados', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "Juzgados" x
UNION ALL SELECT 'OpcionesCatalogo', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "OpcionesCatalogo" x
UNION ALL SELECT 'AspNetUsers', count(*), md5(string_agg(x::text, '|' ORDER BY x::text)) FROM "AspNetUsers" x
-- Columnas originales de envíos (las nuevas se comparan aparte).
UNION ALL SELECT 'EnviosCobro(columnas originales)', count(*), md5(string_agg(concat_ws(',', x."EnvioCobroExpedienteId", x."ExpedienteId", x."TipoDocumento", x."FechaEnvio", x."AgendaGeneracionReglaId", x."FechaRetiro", x."UsuarioRetiro", x."FechaCreacion", x."UsuarioCreacion", x."FechaModificacion", x."UsuarioModificacion", x."Activo"), '|' ORDER BY x."EnvioCobroExpedienteId")) FROM "EnviosCobroExpedientes" x
-- Tipos administrativos sin la columna nueva.
UNION ALL SELECT 'TiposExpAdm(columnas originales)', count(*), md5(string_agg(concat_ws(',', x."TipoExpedienteAdministrativoId", x."Nombre", x."FechaCreacion", x."UsuarioCreacion", x."FechaModificacion", x."UsuarioModificacion", x."Activo"), '|' ORDER BY x."TipoExpedienteAdministrativoId")) FROM "TiposExpedienteAdministrativo" x
ORDER BY 1;

SELECT 'migraciones' t, count(*), max("MigrationId") FROM "__EFMigrationsHistory";
SELECT 'ids maximos' t, (SELECT max("CasoId") FROM "Casos") caso, (SELECT max("ExpedienteId") FROM "Expedientes") judicial,
  (SELECT max("EnvioCobroExpedienteId") FROM "EnviosCobroExpedientes") envio, (SELECT max("AgendaGeneracionReglaId") FROM "AgendaGeneracionesReglas") agr,
  (SELECT max("EntradaAgendaId") FROM "EntradasAgenda") entrada, (SELECT max("RecordatorioAgendaId") FROM "RecordatoriosAgenda") recordatorio;
