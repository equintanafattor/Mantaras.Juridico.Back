using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mantaras.Juridico.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RegistrarHistorialSincronizacionFeriados : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SincronizacionesCalendarioFeriados",
                columns: table => new
                {
                    SincronizacionCalendarioFeriadosId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Anio = table.Column<int>(type: "integer", nullable: false),
                    Fuente = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    UrlFuente = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    FechaPublicacionFuente = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FechaSincronizacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsuarioSincronizacion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ClaveConfirmacion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Creados = table.Column<int>(type: "integer", nullable: false),
                    Actualizados = table.Column<int>(type: "integer", nullable: false),
                    Existentes = table.Column<int>(type: "integer", nullable: false),
                    Conflictos = table.Column<int>(type: "integer", nullable: false),
                    RevisionIncluidos = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SincronizacionesCalendarioFeriados", x => x.SincronizacionCalendarioFeriadosId);
                    table.ForeignKey(
                        name: "FK_SincronizacionesCalendarioFeriados_CalendariosFeriadosImpor~",
                        column: x => x.Anio,
                        principalTable: "CalendariosFeriadosImportados",
                        principalColumn: "Anio",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SincronizacionesCalendarioFeriados_Anio_FechaSincronizacion",
                table: "SincronizacionesCalendarioFeriados",
                columns: new[] { "Anio", "FechaSincronizacion" });

            // Conserva la procedencia de lo ya importado: una fila por calendario con su
            // última confirmación tal como estaba (fuente, URL y fecha de publicación
            // originales). Las confirmaciones anteriores a esa no se guardaban.
            migrationBuilder.Sql(
                """
                INSERT INTO "SincronizacionesCalendarioFeriados" (
                    "Anio", "Fuente", "UrlFuente", "FechaPublicacionFuente", "FechaSincronizacion",
                    "UsuarioSincronizacion", "ClaveConfirmacion", "Creados", "Actualizados",
                    "Existentes", "Conflictos", "RevisionIncluidos"
                )
                SELECT
                    "Anio", "Fuente", "UrlFuente", "FechaPublicacionFuente", "FechaSincronizacion",
                    "UsuarioSincronizacion", "UltimaClaveConfirmacion", "Creados", "Actualizados",
                    "Existentes", "Conflictos", "RevisionIncluidos"
                FROM "CalendariosFeriadosImportados"
                ORDER BY "Anio";
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SincronizacionesCalendarioFeriados");
        }
    }
}
