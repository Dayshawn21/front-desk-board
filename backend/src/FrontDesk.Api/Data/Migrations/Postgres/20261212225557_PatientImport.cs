using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FrontDesk.Api.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class PatientImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PatientImportIds",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PatientId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatientImportIds", x => new { x.PracticeId, x.ExternalId });
                    table.ForeignKey(
                        name: "FK_PatientImportIds_Patients_PatientId",
                        column: x => x.PatientId,
                        principalTable: "Patients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PatientImportIds_Practices_PracticeId",
                        column: x => x.PracticeId,
                        principalTable: "Practices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PatientImportIds_PatientId",
                table: "PatientImportIds",
                column: "PatientId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PatientImportIds");
        }
    }
}
