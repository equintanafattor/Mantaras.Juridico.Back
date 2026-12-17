using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mantaras.Juridico.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeguimientoMovimiento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ClaveSeguimiento",
                table: "Observaciones",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HuellaSeguimiento",
                table: "Observaciones",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResumenSeguimiento",
                table: "Observaciones",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiasHabilesMovimiento",
                table: "EntradasAgenda",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FechaBaseMovimiento",
                table: "EntradasAgenda",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ObservacionOrigenId",
                table: "EntradasAgenda",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Observaciones_ClaveSeguimiento",
                table: "Observaciones",
                column: "ClaveSeguimiento",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EntradasAgenda_ObservacionOrigenId",
                table: "EntradasAgenda",
                column: "ObservacionOrigenId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_EntradasAgenda_Observaciones_ObservacionOrigenId",
                table: "EntradasAgenda",
                column: "ObservacionOrigenId",
                principalTable: "Observaciones",
                principalColumn: "ObservacionId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EntradasAgenda_Observaciones_ObservacionOrigenId",
                table: "EntradasAgenda");

            migrationBuilder.DropIndex(
                name: "IX_Observaciones_ClaveSeguimiento",
                table: "Observaciones");

            migrationBuilder.DropIndex(
                name: "IX_EntradasAgenda_ObservacionOrigenId",
                table: "EntradasAgenda");

            migrationBuilder.DropColumn(
                name: "ResumenSeguimiento",
                table: "Observaciones");

            migrationBuilder.DropColumn(
                name: "ClaveSeguimiento",
                table: "Observaciones");

            migrationBuilder.DropColumn(
                name: "HuellaSeguimiento",
                table: "Observaciones");

            migrationBuilder.DropColumn(
                name: "DiasHabilesMovimiento",
                table: "EntradasAgenda");

            migrationBuilder.DropColumn(
                name: "FechaBaseMovimiento",
                table: "EntradasAgenda");

            migrationBuilder.DropColumn(
                name: "ObservacionOrigenId",
                table: "EntradasAgenda");
        }
    }
}
