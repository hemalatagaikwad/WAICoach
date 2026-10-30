using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using WaiCoach.Api.Data;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    [DbContext(typeof(WaiCoachDbContext))]
    [Migration("20261029120000_AddMeetingOrganizerEmail")]
    public partial class AddMeetingOrganizerEmail : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OrganizerEmail",
                table: "MeetingSchedules",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrganizerEmail",
                table: "MeetingSchedules");
        }
    }
}
