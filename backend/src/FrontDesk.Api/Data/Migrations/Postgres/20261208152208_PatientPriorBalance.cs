using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FrontDesk.Api.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class PatientPriorBalance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PriorBalanceCents",
                table: "Patients",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Existing seed patients get their balances (see SeedPriorBalances).
            SeedPriorBalances.Fill(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PriorBalanceCents",
                table: "Patients");
        }
    }
}
