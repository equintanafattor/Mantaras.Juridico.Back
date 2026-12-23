\pset footer off
SELECT e."EnvioCobroExpedienteId" envio, e."ExpedienteId" judicial, e."TipoDocumento" doc, e."FechaEnvio",
       e."FechaRetiro" IS NOT NULL retirado, e."AgendaGeneracionReglaId" agr, g."EntradaAgendaId" entrada,
       ea."Estado" estado_entrada, ea."FechaVencimiento", ea."FechaInicio",
       (SELECT count(*) FROM "RecordatoriosAgenda" r WHERE r."EntradaAgendaId" = g."EntradaAgendaId") recordatorios,
       (SELECT string_agg(ce."CasoId"::text, ',' ORDER BY ce."CasoId") FROM "CasosExpedientes" ce WHERE ce."ExpedienteId" = e."ExpedienteId") casos_del_judicial
FROM "EnviosCobroExpedientes" e
JOIN "AgendaGeneracionesReglas" g ON g."AgendaGeneracionReglaId" = e."AgendaGeneracionReglaId"
JOIN "EntradasAgenda" ea ON ea."EntradaAgendaId" = g."EntradaAgendaId"
ORDER BY 1;
SELECT "TipoExpedienteAdministrativoId" id, "Nombre", "Activo", (SELECT count(*) FROM "Casos" c WHERE c."TipoExpedienteAdministrativoId" = t."TipoExpedienteAdministrativoId") casos
FROM "TiposExpedienteAdministrativo" t WHERE upper("Nombre") LIKE '%SENTENCIA%';
