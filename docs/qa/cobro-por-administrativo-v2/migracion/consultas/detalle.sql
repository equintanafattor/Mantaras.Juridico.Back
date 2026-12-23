\pset footer off
-- Huella por fila de todo lo vinculado a los envíos de cobro (solo ids y md5).
SELECT 'envio' t, x."EnvioCobroExpedienteId" id, md5(concat_ws(',', x."EnvioCobroExpedienteId", x."ExpedienteId", x."TipoDocumento", x."FechaEnvio", x."AgendaGeneracionReglaId", x."FechaRetiro", x."UsuarioRetiro", x."FechaCreacion", x."UsuarioCreacion", x."FechaModificacion", x."UsuarioModificacion", x."Activo")) h FROM "EnviosCobroExpedientes" x
UNION ALL SELECT 'agr', g."AgendaGeneracionReglaId", md5(g::text) FROM "AgendaGeneracionesReglas" g WHERE g."AgendaGeneracionReglaId" IN (SELECT "AgendaGeneracionReglaId" FROM "EnviosCobroExpedientes")
UNION ALL SELECT 'entrada', a."EntradaAgendaId", md5(a::text) FROM "EntradasAgenda" a WHERE a."EntradaAgendaId" IN (SELECT g."EntradaAgendaId" FROM "AgendaGeneracionesReglas" g JOIN "EnviosCobroExpedientes" e USING ("AgendaGeneracionReglaId"))
UNION ALL SELECT 'recordatorio', r."RecordatorioAgendaId", md5(r::text) FROM "RecordatoriosAgenda" r WHERE r."EntradaAgendaId" IN (SELECT g."EntradaAgendaId" FROM "AgendaGeneracionesReglas" g JOIN "EnviosCobroExpedientes" e USING ("AgendaGeneracionReglaId"))
UNION ALL SELECT 'entrada-judicial', l."EntradaAgendaId", md5(l::text) FROM "EntradasAgendaExpedientes" l WHERE l."EntradaAgendaId" IN (SELECT g."EntradaAgendaId" FROM "AgendaGeneracionesReglas" g JOIN "EnviosCobroExpedientes" e USING ("AgendaGeneracionReglaId"))
UNION ALL SELECT 'entrada-caso', l."EntradaAgendaId", md5(l::text) FROM "EntradasAgendaCasos" l WHERE l."EntradaAgendaId" IN (SELECT g."EntradaAgendaId" FROM "AgendaGeneracionesReglas" g JOIN "EnviosCobroExpedientes" e USING ("AgendaGeneracionReglaId"))
UNION ALL SELECT 'entrada-cliente', l."EntradaAgendaId", md5(l::text) FROM "EntradasAgendaClientes" l WHERE l."EntradaAgendaId" IN (SELECT g."EntradaAgendaId" FROM "AgendaGeneracionesReglas" g JOIN "EnviosCobroExpedientes" e USING ("AgendaGeneracionReglaId"))
UNION ALL SELECT 'caso-judicial', ce."ExpedienteId" * 100000 + ce."CasoId", md5(ce::text) FROM "CasosExpedientes" ce WHERE ce."ExpedienteId" IN (SELECT "ExpedienteId" FROM "EnviosCobroExpedientes")
ORDER BY 1, 2, 3;
