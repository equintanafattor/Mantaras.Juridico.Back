-- Solo lectura: lista las entradas de regla sin vencimiento. No modifica datos.
-- La consulta es la misma del brief. La cantidad de afectadas es la cantidad de EntradaAgendaId distintos.
BEGIN TRANSACTION READ ONLY;

SELECT e."EntradaAgendaId", e."Titulo", e."Estado", e."FechaInicio", e."FechaFin",
       r."Nombre" AS "Regla", g."FechaBase", c."ExpedienteId" AS "ExpedienteDeCobro"
FROM "EntradasAgenda" e
JOIN "AgendaGeneracionesReglas" g ON g."EntradaAgendaId" = e."EntradaAgendaId"
JOIN "ReglasVencimiento" r ON r."ReglaVencimientoId" = g."ReglaVencimientoId"
LEFT JOIN "EnviosCobroExpedientes" c
       ON c."AgendaGeneracionReglaId" = g."AgendaGeneracionReglaId" AND c."Activo"
WHERE e."FechaVencimiento" IS NULL
ORDER BY e."EntradaAgendaId";

ROLLBACK;
