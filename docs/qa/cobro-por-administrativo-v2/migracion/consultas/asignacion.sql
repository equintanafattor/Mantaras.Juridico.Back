\pset footer off
SELECT 'envio sin caso' t, count(*) FROM "EnviosCobroExpedientes" e WHERE e."CasoId" IS NULL OR NOT EXISTS (SELECT 1 FROM "Casos" c WHERE c."CasoId" = e."CasoId")
UNION ALL SELECT 'envio con caso no vinculado a su judicial', count(*) FROM "EnviosCobroExpedientes" e WHERE NOT EXISTS (SELECT 1 FROM "CasosExpedientes" ce WHERE ce."CasoId" = e."CasoId" AND ce."ExpedienteId" = e."ExpedienteId")
UNION ALL SELECT 'tipos con codigo SENTENCIA_JUDICIAL', count(*) FROM "TiposExpedienteAdministrativo" WHERE "Codigo" = 'SENTENCIA_JUDICIAL';
SELECT e."EnvioCobroExpedienteId" envio, e."CasoId" caso, e."PlazoCantidad" IS NULL AND e."PlazoTipoDias" IS NULL plazo_no_registrado FROM "EnviosCobroExpedientes" e ORDER BY 1;
