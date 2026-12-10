using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskSlot.Data.Migrations
{
    /// <inheritdoc />
    public partial class ActiveReservationBookedOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Reservations_ActivePerService",
                table: "Reservations");

            migrationBuilder.CreateIndex(
                name: "UX_Reservations_ActivePerService",
                table: "Reservations",
                columns: new[] { "Sam", "ServiceId" },
                unique: true,
                filter: "\"Status\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Reservations_ActivePerService",
                table: "Reservations");

            migrationBuilder.CreateIndex(
                name: "UX_Reservations_ActivePerService",
                table: "Reservations",
                columns: new[] { "Sam", "ServiceId" },
                unique: true,
                filter: "\"Status\" IN (0, 1)");
        }
    }
}
