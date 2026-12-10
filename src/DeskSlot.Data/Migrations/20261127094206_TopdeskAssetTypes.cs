using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskSlot.Data.Migrations
{
    /// <inheritdoc />
    public partial class TopdeskAssetTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TopdeskAssetType",
                table: "Services");

            migrationBuilder.DropColumn(
                name: "YearFrom",
                table: "Services");

            migrationBuilder.DropColumn(
                name: "YearTo",
                table: "Services");

            migrationBuilder.AddColumn<bool>(
                name: "ShowWhenCombined",
                table: "Services",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ServiceAssetTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ServiceId = table.Column<int>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    TemplateId = table.Column<string>(type: "TEXT", nullable: false),
                    TemplateName = table.Column<string>(type: "TEXT", nullable: false),
                    PurchasedFrom = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PurchasedUntil = table.Column<DateOnly>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceAssetTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceAssetTypes_Services_ServiceId",
                        column: x => x.ServiceId,
                        principalTable: "Services",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceAssetTypes_ServiceId",
                table: "ServiceAssetTypes",
                column: "ServiceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ServiceAssetTypes");

            migrationBuilder.DropColumn(
                name: "ShowWhenCombined",
                table: "Services");

            migrationBuilder.AddColumn<string>(
                name: "TopdeskAssetType",
                table: "Services",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "YearFrom",
                table: "Services",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "YearTo",
                table: "Services",
                type: "INTEGER",
                nullable: true);
        }
    }
}
