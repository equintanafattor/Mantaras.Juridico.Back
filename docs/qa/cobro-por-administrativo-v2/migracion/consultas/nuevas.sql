\pset footer off
SELECT e."EnvioCobroExpedienteId" envio, e."ExpedienteId" judicial, e."CasoId" caso,
       e."CasoId" IN (SELECT ce."CasoId" FROM "CasosExpedientes" ce WHERE ce."ExpedienteId" = e."ExpedienteId") caso_vinculado,
       e."PlazoCantidad" IS NULL plazo_cant_nulo, e."PlazoTipoDias" IS NULL plazo_tipo_nulo, e."ClaveSolicitud" IS NULL clave_nula,
       e."FechaAnulacion" IS NULL AND e."UsuarioAnulacion" IS NULL AND e."MotivoAnulacion" IS NULL sin_anulacion
FROM "EnviosCobroExpedientes" e ORDER BY 1;
SELECT "TipoExpedienteAdministrativoId" id, "Codigo" FROM "TiposExpedienteAdministrativo" WHERE "Codigo" IS NOT NULL;
SELECT 'AGR nuevas' t, count(*) FROM "AgendaGeneracionesReglas" WHERE "AgendaGeneracionReglaId" > 4;
