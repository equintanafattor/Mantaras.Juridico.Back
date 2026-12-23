\pset footer off
SELECT 'envio sin judicial' t, count(*) FROM "EnviosCobroExpedientes" e WHERE NOT EXISTS (SELECT 1 FROM "Expedientes" x WHERE x."ExpedienteId" = e."ExpedienteId")
UNION ALL SELECT 'envio sin seguimiento', count(*) FROM "EnviosCobroExpedientes" e WHERE NOT EXISTS (SELECT 1 FROM "AgendaGeneracionesReglas" g WHERE g."AgendaGeneracionReglaId" = e."AgendaGeneracionReglaId")
UNION ALL SELECT 'seguimiento sin entrada', count(*) FROM "AgendaGeneracionesReglas" g WHERE g."EntradaAgendaId" IS NOT NULL AND NOT EXISTS (SELECT 1 FROM "EntradasAgenda" a WHERE a."EntradaAgendaId" = g."EntradaAgendaId")
UNION ALL SELECT 'aviso sin entrada', count(*) FROM "RecordatoriosAgenda" r WHERE NOT EXISTS (SELECT 1 FROM "EntradasAgenda" a WHERE a."EntradaAgendaId" = r."EntradaAgendaId")
UNION ALL SELECT 'entrada-judicial huerfano', count(*) FROM "EntradasAgendaExpedientes" l WHERE NOT EXISTS (SELECT 1 FROM "EntradasAgenda" a WHERE a."EntradaAgendaId" = l."EntradaAgendaId") OR NOT EXISTS (SELECT 1 FROM "Expedientes" x WHERE x."ExpedienteId" = l."ExpedienteId")
UNION ALL SELECT 'entrada-caso huerfano', count(*) FROM "EntradasAgendaCasos" l WHERE NOT EXISTS (SELECT 1 FROM "EntradasAgenda" a WHERE a."EntradaAgendaId" = l."EntradaAgendaId") OR NOT EXISTS (SELECT 1 FROM "Casos" x WHERE x."CasoId" = l."CasoId")
UNION ALL SELECT 'entrada-cliente huerfano', count(*) FROM "EntradasAgendaClientes" l WHERE NOT EXISTS (SELECT 1 FROM "EntradasAgenda" a WHERE a."EntradaAgendaId" = l."EntradaAgendaId") OR NOT EXISTS (SELECT 1 FROM "Clientes" x WHERE x."ClienteId" = l."ClienteId")
UNION ALL SELECT 'caso-judicial huerfano', count(*) FROM "CasosExpedientes" l WHERE NOT EXISTS (SELECT 1 FROM "Casos" x WHERE x."CasoId" = l."CasoId") OR NOT EXISTS (SELECT 1 FROM "Expedientes" x WHERE x."ExpedienteId" = l."ExpedienteId")
UNION ALL SELECT 'caso-cliente huerfano', count(*) FROM "CasosClientes" l WHERE NOT EXISTS (SELECT 1 FROM "Casos" x WHERE x."CasoId" = l."CasoId") OR NOT EXISTS (SELECT 1 FROM "Clientes" x WHERE x."ClienteId" = l."ClienteId")
UNION ALL SELECT 'caso con tipo inexistente', count(*) FROM "Casos" c WHERE c."TipoExpedienteAdministrativoId" IS NOT NULL AND NOT EXISTS (SELECT 1 FROM "TiposExpedienteAdministrativo" t WHERE t."TipoExpedienteAdministrativoId" = c."TipoExpedienteAdministrativoId")
ORDER BY 1;
