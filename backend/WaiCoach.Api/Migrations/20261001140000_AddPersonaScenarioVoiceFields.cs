using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using WaiCoach.Api.Data;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    [DbContext(typeof(WaiCoachDbContext))]
    [Migration("20261001140000_AddPersonaScenarioVoiceFields")]
    public partial class AddPersonaScenarioVoiceFields : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Gender",
                table: "Personas",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Neutral");

            migrationBuilder.AddColumn<string>(
                name: "VoiceName",
                table: "Personas",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PersonaGender",
                table: "Scenarios",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Neutral");

            migrationBuilder.AddColumn<string>(
                name: "VoiceName",
                table: "Scenarios",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE Personas
                SET Gender = N'Male', VoiceName = N'en-US-GuyNeural'
                WHERE Id = '55555555-5555-5555-5555-555555555555';
                """);

            migrationBuilder.Sql(
                """
                UPDATE Scenarios
                SET PersonaGender = N'Male', VoiceName = N'en-US-GuyNeural'
                WHERE Id = '22222222-2222-2222-2222-222222222222';
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Gender", table: "Personas");
            migrationBuilder.DropColumn(name: "VoiceName", table: "Personas");
            migrationBuilder.DropColumn(name: "PersonaGender", table: "Scenarios");
            migrationBuilder.DropColumn(name: "VoiceName", table: "Scenarios");
        }
    }
}
