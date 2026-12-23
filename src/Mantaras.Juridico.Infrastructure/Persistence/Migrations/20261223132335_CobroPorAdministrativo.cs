using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mantaras.Juridico.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cobro por administrativo.
    ///
    /// - TiposExpedienteAdministrativo.Codigo: marca SENTENCIA_JUDICIAL en el tipo existente cuyo
    ///   nombre normalizado es "SENTENCIA JUDICIAL" (el de menor id si hubiera variantes). Si no hay
    ///   ninguno, lo crea. No cambia nombres ni auditoría de los tipos existentes.
    /// - EnviosCobroExpedientes pasa a admitir varios envíos por judicial, cada uno con su
    ///   administrativo (CasoId), su plazo, su clave de solicitud y su anulación.
    /// - Envíos existentes: solo se completa CasoId (ver <see cref="AtribuirEnvios"/>). Plazo y clave
    ///   quedan en NULL («Plazo no registrado»). No se tocan retiros, auditoría, generaciones,
    ///   entradas de Agenda, estados, fechas ni recordatorios: no se recalcula ni se genera nada.
    /// </summary>
    public partial class CobroPorAdministrativo : Migration
    {
        public const string CodigoSentencia = "SENTENCIA_JUDICIAL";

        public const string MarcarTipoSentencia = $"""
            UPDATE "TiposExpedienteAdministrativo"
            SET "Codigo" = '{CodigoSentencia}'
            WHERE "TipoExpedienteAdministrativoId" = (
                SELECT t."TipoExpedienteAdministrativoId"
                FROM "TiposExpedienteAdministrativo" t
                WHERE upper(btrim(regexp_replace(t."Nombre", '\s+', ' ', 'g'))) = 'SENTENCIA JUDICIAL'
                ORDER BY t."TipoExpedienteAdministrativoId"
                LIMIT 1
            );

            INSERT INTO "TiposExpedienteAdministrativo"
                ("Nombre", "Codigo", "FechaCreacion", "UsuarioCreacion", "Activo")
            SELECT 'SENTENCIA JUDICIAL', '{CodigoSentencia}', TIMESTAMPTZ '2026-12-23 00:00:00+00', 'Sistema', TRUE
            WHERE NOT EXISTS (
                SELECT 1 FROM "TiposExpedienteAdministrativo" WHERE "Codigo" = '{CodigoSentencia}'
            );
            """;

        // Cada envío existente pasa al administrativo de cobro de su judicial: el administrativo
        // SENTENCIA JUDICIAL vinculado (el de menor id) o, si no hay, el vinculado de menor id.
        // Así el judicial 10 de producción (casos 10 y 30) queda en el caso 30, una sola vez.
        public const string AtribuirEnvios = $"""
            UPDATE "EnviosCobroExpedientes" envio
            SET "CasoId" = (
                SELECT ce."CasoId"
                FROM "CasosExpedientes" ce
                JOIN "Casos" c ON c."CasoId" = ce."CasoId"
                LEFT JOIN "TiposExpedienteAdministrativo" t
                    ON t."TipoExpedienteAdministrativoId" = c."TipoExpedienteAdministrativoId"
                WHERE ce."ExpedienteId" = envio."ExpedienteId"
                ORDER BY (t."Codigo" IS NOT DISTINCT FROM '{CodigoSentencia}') DESC, ce."CasoId"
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
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EnviosCobroExpedientes_ExpedienteId",
                table: "EnviosCobroExpedientes");

            migrationBuilder.AddColumn<string>(
                name: "Codigo",
                table: "TiposExpedienteAdministrativo",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.Sql(MarcarTipoSentencia);

            migrationBuilder.AddColumn<long>(
                name: "CasoId",
                table: "EnviosCobroExpedientes",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql(AtribuirEnvios);

            migrationBuilder.AlterColumn<long>(
                name: "CasoId",
                table: "EnviosCobroExpedientes",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClaveSolicitud",
                table: "EnviosCobroExpedientes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaAnulacion",
                table: "EnviosCobroExpedientes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotivoAnulacion",
                table: "EnviosCobroExpedientes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PlazoCantidad",
                table: "EnviosCobroExpedientes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PlazoTipoDias",
                table: "EnviosCobroExpedientes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UsuarioAnulacion",
                table: "EnviosCobroExpedientes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TiposExpedienteAdministrativo_Codigo",
                table: "TiposExpedienteAdministrativo",
                column: "Codigo",
                unique: true,
                filter: "\"Codigo\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EnviosCobroExpedientes_CasoId",
                table: "EnviosCobroExpedientes",
                column: "CasoId");

            migrationBuilder.CreateIndex(
                name: "IX_EnviosCobroExpedientes_CasoId_ClaveSolicitud",
                table: "EnviosCobroExpedientes",
                columns: new[] { "CasoId", "ClaveSolicitud" },
                unique: true,
                filter: "\"ClaveSolicitud\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EnviosCobroExpedientes_ExpedienteId",
                table: "EnviosCobroExpedientes",
                column: "ExpedienteId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EnviosCobroExpedientes_Anulacion",
                table: "EnviosCobroExpedientes",
                sql: "num_nonnulls(\"FechaAnulacion\", \"UsuarioAnulacion\") IN (0, 2) AND (\"MotivoAnulacion\" IS NULL OR \"FechaAnulacion\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EnviosCobroExpedientes_AnuladoORetirado",
                table: "EnviosCobroExpedientes",
                sql: "num_nonnulls(\"FechaAnulacion\", \"FechaRetiro\") <= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EnviosCobroExpedientes_Plazo",
                table: "EnviosCobroExpedientes",
                sql: "num_nonnulls(\"PlazoCantidad\", \"PlazoTipoDias\") IN (0, 2) AND (\"PlazoCantidad\" IS NULL OR \"PlazoCantidad\" BETWEEN 1 AND 3650) AND (\"PlazoTipoDias\" IS NULL OR \"PlazoTipoDias\" IN (1, 2))");

            migrationBuilder.AddForeignKey(
                name: "FK_EnviosCobroExpedientes_Casos_CasoId",
                table: "EnviosCobroExpedientes",
                column: "CasoId",
                principalTable: "Casos",
                principalColumn: "CasoId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // El esquema anterior admite un solo envío por judicial y no tiene anulación ni plazo:
            // volver atrás con datos nuevos los perdería. En ese caso, restaurar desde un backup.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM "EnviosCobroExpedientes"
                        WHERE "FechaAnulacion" IS NOT NULL
                           OR "PlazoCantidad" IS NOT NULL
                           OR "ClaveSolicitud" IS NOT NULL
                    ) OR EXISTS (
                        SELECT 1 FROM "EnviosCobroExpedientes" WHERE "Activo"
                        GROUP BY "ExpedienteId" HAVING count(*) > 1
                    ) THEN
                        RAISE EXCEPTION 'CobroPorAdministrativo: hay envíos registrados o anulados con cobro por administrativo. Revertir los perdería: restaurá un backup.';
                    END IF;
                END $$;
                """
            );

            migrationBuilder.DropForeignKey(
                name: "FK_EnviosCobroExpedientes_Casos_CasoId",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropIndex(
                name: "IX_TiposExpedienteAdministrativo_Codigo",
                table: "TiposExpedienteAdministrativo");

            migrationBuilder.DropIndex(
                name: "IX_EnviosCobroExpedientes_CasoId",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropIndex(
                name: "IX_EnviosCobroExpedientes_CasoId_ClaveSolicitud",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropIndex(
                name: "IX_EnviosCobroExpedientes_ExpedienteId",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EnviosCobroExpedientes_Anulacion",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EnviosCobroExpedientes_AnuladoORetirado",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EnviosCobroExpedientes_Plazo",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "Codigo",
                table: "TiposExpedienteAdministrativo");

            migrationBuilder.DropColumn(
                name: "CasoId",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "ClaveSolicitud",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "FechaAnulacion",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "MotivoAnulacion",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "PlazoCantidad",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "PlazoTipoDias",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "UsuarioAnulacion",
                table: "EnviosCobroExpedientes");

            migrationBuilder.CreateIndex(
                name: "IX_EnviosCobroExpedientes_ExpedienteId",
                table: "EnviosCobroExpedientes",
                column: "ExpedienteId",
                unique: true,
                filter: "\"Activo\"");
        }
    }
}
