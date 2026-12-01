using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mantaras.Juridico.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarRetiroCobro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FechaRetiro",
                table: "EnviosCobroExpedientes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UsuarioRetiro",
                table: "EnviosCobroExpedientes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_EnviosCobroExpedientes_Retiro",
                table: "EnviosCobroExpedientes",
                sql: "num_nonnulls(\"FechaRetiro\", \"UsuarioRetiro\") IN (0, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Falla si hay retiros: revertir borraría quién y cuándo los hizo, y los
            // judiciales volverían al listado. Hay que resolverlos antes.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "EnviosCobroExpedientes" WHERE "FechaRetiro" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Hay retiros de cobro registrados: revertir la migración borraría su auditoría.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_EnviosCobroExpedientes_Retiro",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "FechaRetiro",
                table: "EnviosCobroExpedientes");

            migrationBuilder.DropColumn(
                name: "UsuarioRetiro",
                table: "EnviosCobroExpedientes");
        }
    }
}
