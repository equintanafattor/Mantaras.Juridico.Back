\pset footer off
\pset tuples_only on
SELECT 'caso', x."CasoId"::text, md5(x::text) FROM "Casos" x
UNION ALL SELECT 'expediente', x."ExpedienteId"::text, md5(x::text) FROM "Expedientes" x
UNION ALL SELECT 'caso-cliente', x."CasoId"||'-'||x."ClienteId", md5(x::text) FROM "CasosClientes" x
UNION ALL SELECT 'caso-expediente', x."CasoId"||'-'||x."ExpedienteId", md5(x::text) FROM "CasosExpedientes" x
ORDER BY 1, 2;
