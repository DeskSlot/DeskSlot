using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskSlot.Data.Migrations
{
    /// <inheritdoc />
    public partial class CalendarOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The unused column goes. SQLite (3.35 and later) drops it in place, inside the migration's
            // transaction; EF's DropColumn would rebuild the whole table with foreign keys off, outside the transaction.
            migrationBuilder.Sql("""ALTER TABLE "Reservations" DROP COLUMN "ExchangeStatus";""");

            migrationBuilder.CreateTable(
                name: "CalendarSync",
                columns: table => new
                {
                    ReservationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    DesiredVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    SyncedVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    ExternalVersion = table.Column<string>(type: "TEXT", nullable: true),
                    Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    FirstFailureUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    NextAttemptUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LockedUntilUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastErrorCode = table.Column<string>(type: "TEXT", nullable: true),
                    LastErrorText = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarSync", x => x.ReservationId);
                    table.ForeignKey(
                        name: "FK_CalendarSync_Reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSync_State_NextAttemptUtc",
                table: "CalendarSync",
                columns: new[] { "State", "NextAttemptUtc" });

            // Existing reservations (future and past) never get an appointment afterwards: NotNeeded (3), already
            // synced at version 1. Only reservations made from now on are Pending.
            migrationBuilder.Sql("""
                INSERT INTO "CalendarSync" ("ReservationId", "State", "DesiredVersion", "SyncedVersion", "Attempts", "NextAttemptUtc", "UpdatedUtc")
                SELECT "Id", 3, 1, 1, 0, "ModifiedUtc", "ModifiedUtc" FROM "Reservations";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CalendarSync");

            migrationBuilder.AddColumn<string>(
                name: "ExchangeStatus",
                table: "Reservations",
                type: "TEXT",
                nullable: false,
                defaultValue: "Pending");
        }
    }
}
