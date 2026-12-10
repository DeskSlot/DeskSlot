using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskSlot.Data.Migrations
{
    /// <summary>
    /// An own text of the appointment per service, and the instructions become edited text (HTML). The
    /// instructions saved before were plain text from a text field; they become one paragraph with the same visible
    /// text (&amp;, &lt; and &gt; encoded, line breaks as &lt;br&gt;), exactly as RichText.FromPlainText (a test compares
    /// both). Down removes only the new column; the instructions stay HTML.
    /// </summary>
    public partial class InstructionsAsHtml : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AppointmentText",
                table: "Services",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(
                "UPDATE \"Services\" SET \"Instructions\" = '<p>' || " +
                "replace(replace(replace(replace(replace(\"Instructions\", char(13), ''), '&', '&amp;'), '<', '&lt;'), '>', '&gt;'), char(10), '<br>') " +
                "|| '</p>' WHERE \"Instructions\" <> '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AppointmentText",
                table: "Services");
        }
    }
}
