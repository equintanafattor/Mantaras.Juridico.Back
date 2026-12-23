START TRANSACTION;

DROP INDEX "IX_EnviosCobroExpedientes_ExpedienteId";

ALTER TABLE "TiposExpedienteAdministrativo" ADD "Codigo" character varying(50);

UPDATE "TiposExpedienteAdministrativo"
SET "Codigo" = 'SENTENCIA_JUDICIAL'
WHERE "TipoExpedienteAdministrativoId" = (
    SELECT t."TipoExpedienteAdministrativoId"
    FROM "TiposExpedienteAdministrativo" t
    WHERE upper(btrim(regexp_replace(t."Nombre", '\s+', ' ', 'g'))) = 'SENTENCIA JUDICIAL'
    ORDER BY t."TipoExpedienteAdministrativoId"
    LIMIT 1
);

INSERT INTO "TiposExpedienteAdministrativo"
    ("Nombre", "Codigo", "FechaCreacion", "UsuarioCreacion", "Activo")
SELECT 'SENTENCIA JUDICIAL', 'SENTENCIA_JUDICIAL', TIMESTAMPTZ '2026-12-23 00:00:00+00', 'Sistema', TRUE
WHERE NOT EXISTS (
    SELECT 1 FROM "TiposExpedienteAdministrativo" WHERE "Codigo" = 'SENTENCIA_JUDICIAL'
);

ALTER TABLE "EnviosCobroExpedientes" ADD "CasoId" bigint;

UPDATE "EnviosCobroExpedientes" envio
SET "CasoId" = (
    SELECT ce."CasoId"
    FROM "CasosExpedientes" ce
    JOIN "Casos" c ON c."CasoId" = ce."CasoId"
    LEFT JOIN "TiposExpedienteAdministrativo" t
        ON t."TipoExpedienteAdministrativoId" = c."TipoExpedienteAdministrativoId"
    WHERE ce."ExpedienteId" = envio."ExpedienteId"
    ORDER BY (t."Codigo" IS NOT DISTINCT FROM 'SENTENCIA_JUDICIAL') DESC, ce."CasoId"
    LIMIT 1
)
WHERE envio."CasoId" IS NULL;

DO $$
DECLARE sin_caso text;
BEGIN
    SELECT string_agg("EnvioCobroExpedienteId"::text, ', ' ORDER BY "EnvioCobroExpedienteId")
    INTO sin_caso
    FROM "EnviosCobroExpedientes" WHERE "CasoId" IS NULL;

    IF sin_caso IS NOT NULL THEN
        RAISE EXCEPTION 'CobroPorAdministrativo: envíos de cobro sin administrativo vinculado a su judicial: %. Vinculá un administrativo a esos judiciales y volvé a migrar.', sin_caso;
    END IF;
END $$;

ALTER TABLE "EnviosCobroExpedientes" ALTER COLUMN "CasoId" SET NOT NULL;

ALTER TABLE "EnviosCobroExpedientes" ADD "ClaveSolicitud" character varying(100);

ALTER TABLE "EnviosCobroExpedientes" ADD "FechaAnulacion" timestamp with time zone;

ALTER TABLE "EnviosCobroExpedientes" ADD "MotivoAnulacion" character varying(500);

ALTER TABLE "EnviosCobroExpedientes" ADD "PlazoCantidad" integer;

ALTER TABLE "EnviosCobroExpedientes" ADD "PlazoTipoDias" integer;

ALTER TABLE "EnviosCobroExpedientes" ADD "UsuarioAnulacion" character varying(100);

CREATE UNIQUE INDEX "IX_TiposExpedienteAdministrativo_Codigo" ON "TiposExpedienteAdministrativo" ("Codigo") WHERE "Codigo" IS NOT NULL;

CREATE INDEX "IX_EnviosCobroExpedientes_CasoId" ON "EnviosCobroExpedientes" ("CasoId");

CREATE UNIQUE INDEX "IX_EnviosCobroExpedientes_CasoId_ClaveSolicitud" ON "EnviosCobroExpedientes" ("CasoId", "ClaveSolicitud") WHERE "ClaveSolicitud" IS NOT NULL;

CREATE INDEX "IX_EnviosCobroExpedientes_ExpedienteId" ON "EnviosCobroExpedientes" ("ExpedienteId");

ALTER TABLE "EnviosCobroExpedientes" ADD CONSTRAINT "CK_EnviosCobroExpedientes_Anulacion" CHECK (num_nonnulls("FechaAnulacion", "UsuarioAnulacion") IN (0, 2) AND ("MotivoAnulacion" IS NULL OR "FechaAnulacion" IS NOT NULL));

ALTER TABLE "EnviosCobroExpedientes" ADD CONSTRAINT "CK_EnviosCobroExpedientes_AnuladoORetirado" CHECK (num_nonnulls("FechaAnulacion", "FechaRetiro") <= 1);

ALTER TABLE "EnviosCobroExpedientes" ADD CONSTRAINT "CK_EnviosCobroExpedientes_Plazo" CHECK (num_nonnulls("PlazoCantidad", "PlazoTipoDias") IN (0, 2) AND ("PlazoCantidad" IS NULL OR "PlazoCantidad" BETWEEN 1 AND 3650) AND ("PlazoTipoDias" IS NULL OR "PlazoTipoDias" IN (1, 2)));

ALTER TABLE "EnviosCobroExpedientes" ADD CONSTRAINT "FK_EnviosCobroExpedientes_Casos_CasoId" FOREIGN KEY ("CasoId") REFERENCES "Casos" ("CasoId") ON DELETE RESTRICT;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261223132335_CobroPorAdministrativo', '8.0.22');

COMMIT;

