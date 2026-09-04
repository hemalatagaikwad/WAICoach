using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using WaiCoach.Api.Data;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    [DbContext(typeof(WaiCoachDbContext))]
    [Migration("20260831073500_AddMeetingJoinUrl")]
    public partial class AddMeetingJoinUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "CalendarEventId",
                table: "MeetingSchedules",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JoinUrl",
                table: "MeetingSchedules",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "JoinUrl",
                table: "MeetingSchedules");

            migrationBuilder.AlterColumn<string>(
                name: "CalendarEventId",
                table: "MeetingSchedules",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);
        }
    }
}
