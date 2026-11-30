using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mantaras.Juridico.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgendaCargaSimple : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClasePredeterminada",
                table: "TiposEntradaAgenda",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<DateOnly>(
                name: "FechaInicio",
                table: "EntradasAgenda",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<int>(
                name: "Clase",
                table: "EntradasAgenda",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClaveIdempotencia",
                table: "EntradasAgenda",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HuellaIdempotencia",
                table: "EntradasAgenda",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            // Clase inicial según el nombre actual de cada categoría, con las palabras
            // que usa el front para tarea y cita, más «vencimiento». Las que no coinciden quedan en null. No cambia la auditoría.
            migrationBuilder.Sql(
                """
                UPDATE "TiposEntradaAgenda"
                SET "ClasePredeterminada" = CASE
                    WHEN "Nombre" ILIKE '%tarea%' THEN 1
                    WHEN "Nombre" ILIKE '%audiencia%' OR "Nombre" ILIKE '%reuni%'
                        OR "Nombre" ILIKE '%turno%' OR "Nombre" ILIKE '%llamad%' THEN 2
                    WHEN "Nombre" ILIKE '%vencimiento%' THEN 3
                END;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_TiposEntradaAgenda_ClasePredeterminada",
                table: "TiposEntradaAgenda",
                sql: "\"ClasePredeterminada\" IS NULL OR \"ClasePredeterminada\" IN (1, 2, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_EntradasAgenda_ClaveIdempotencia",
                table: "EntradasAgenda",
                column: "ClaveIdempotencia",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_EntradasAgenda_Clase",
                table: "EntradasAgenda",
                sql: "\"Clase\" IS NULL OR \"Clase\" IN (1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EntradasAgenda_Idempotencia",
                table: "EntradasAgenda",
                sql: "num_nonnulls(\"ClaveIdempotencia\", \"HuellaIdempotencia\") IN (0, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EntradasAgenda_SinFecha",
                table: "EntradasAgenda",
                sql: "\"FechaInicio\" IS NOT NULL OR num_nonnulls(\"HoraInicio\", \"FechaFin\", \"HoraFin\", \"FechaVencimiento\", \"HoraVencimiento\", \"RecurrenciaAgendaId\") = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Falla si hay entradas sin fecha: no se les inventa una. Hay que resolverlas antes de revertir.
            migrationBuilder.Sql(
                """ALTER TABLE "EntradasAgenda" ALTER COLUMN "FechaInicio" SET NOT NULL;""");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TiposEntradaAgenda_ClasePredeterminada",
                table: "TiposEntradaAgenda");

            migrationBuilder.DropIndex(
                name: "IX_EntradasAgenda_ClaveIdempotencia",
                table: "EntradasAgenda");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EntradasAgenda_Clase",
                table: "EntradasAgenda");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EntradasAgenda_Idempotencia",
                table: "EntradasAgenda");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EntradasAgenda_SinFecha",
                table: "EntradasAgenda");

            migrationBuilder.DropColumn(
                name: "ClasePredeterminada",
                table: "TiposEntradaAgenda");

            migrationBuilder.DropColumn(
                name: "Clase",
                table: "EntradasAgenda");

            migrationBuilder.DropColumn(
                name: "ClaveIdempotencia",
                table: "EntradasAgenda");

            migrationBuilder.DropColumn(
                name: "HuellaIdempotencia",
                table: "EntradasAgenda");
        }
    }
}
