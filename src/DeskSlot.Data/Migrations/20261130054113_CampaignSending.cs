using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskSlot.Data.Migrations
{
    /// <inheritdoc />
    public partial class CampaignSending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EndedUtc",
                table: "Campaigns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvitationSubject",
                table: "Campaigns",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "InvitationText",
                table: "Campaigns",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PauseReason",
                table: "Campaigns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PausedUtc",
                table: "Campaigns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReminderSubject",
                table: "Campaigns",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ReminderText",
                table: "Campaigns",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReportedDate",
                table: "Campaigns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartedUtc",
                table: "Campaigns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubjectPrefix",
                table: "Campaigns",
                type: "TEXT",
                nullable: false,
                // An existing concept gets the prefix of a new campaign (5), not an empty one.
                defaultValue: "[DeskSlot] ");

            migrationBuilder.CreateTable(
                name: "CampaignPeople",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CampaignId = table.Column<int>(type: "INTEGER", nullable: false),
                    TopdeskId = table.Column<string>(type: "TEXT", nullable: false),
                    Username = table.Column<string>(type: "TEXT", nullable: false),
                    UsernameKey = table.Column<string>(type: "TEXT", nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", nullable: false),
                    Email = table.Column<string>(type: "TEXT", nullable: false),
                    ServiceId = table.Column<int>(type: "INTEGER", nullable: false),
                    Assets = table.Column<string>(type: "TEXT", nullable: true),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    AddedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastMailUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RemindersSent = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<string>(type: "TEXT", nullable: true),
                    ReservationId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Reason = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampaignPeople", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampaignPeople_Campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "Campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CampaignMails",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PersonId = table.Column<int>(type: "INTEGER", nullable: false),
                    CampaignId = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Number = table.Column<int>(type: "INTEGER", nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    FirstFailureUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    NextAttemptUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LockedUntilUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastErrorCode = table.Column<string>(type: "TEXT", nullable: true),
                    LastErrorText = table.Column<string>(type: "TEXT", nullable: true),
                    DraftId = table.Column<string>(type: "TEXT", nullable: true),
                    SentUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampaignMails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampaignMails_CampaignPeople_PersonId",
                        column: x => x.PersonId,
                        principalTable: "CampaignPeople",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CampaignMails_CampaignId_CreatedUtc",
                table: "CampaignMails",
                columns: new[] { "CampaignId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CampaignMails_PersonId_Kind_Number",
                table: "CampaignMails",
                columns: new[] { "PersonId", "Kind", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CampaignMails_SentUtc",
                table: "CampaignMails",
                column: "SentUtc");

            migrationBuilder.CreateIndex(
                name: "IX_CampaignPeople_CampaignId_TopdeskId",
                table: "CampaignPeople",
                columns: new[] { "CampaignId", "TopdeskId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CampaignPeople_Email",
                table: "CampaignPeople",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_CampaignPeople_ReservationId",
                table: "CampaignPeople",
                column: "ReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_CampaignPeople_UsernameKey",
                table: "CampaignPeople",
                column: "UsernameKey");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CampaignMails");

            migrationBuilder.DropTable(
                name: "CampaignPeople");

            migrationBuilder.DropColumn(
                name: "EndedUtc",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "InvitationSubject",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "InvitationText",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "PauseReason",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "PausedUtc",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "ReminderSubject",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "ReminderText",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "ReportedDate",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "StartedUtc",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "SubjectPrefix",
                table: "Campaigns");
        }
    }
}
