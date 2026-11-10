using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using WaiCoach.Api.Data;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    [DbContext(typeof(WaiCoachDbContext))]
    [Migration("20261109120000_AddScenarioPracticeType")]
    public partial class AddScenarioPracticeType : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PracticeType",
                table: "Scenarios",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "RolePlay");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PracticeType",
                table: "Scenarios");
        }
    }
}
