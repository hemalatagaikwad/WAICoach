using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddMeetingVoiceCallFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "JoinUrl",
                table: "MeetingSchedules",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AcsCallConnectionId",
                table: "MeetingSchedules",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OnlineMeetingId",
                table: "MeetingSchedules",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AcsCallConnectionId",
                table: "MeetingSchedules");

            migrationBuilder.DropColumn(
                name: "OnlineMeetingId",
                table: "MeetingSchedules");

            migrationBuilder.AlterColumn<string>(
                name: "JoinUrl",
                table: "MeetingSchedules",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(2000)",
                oldMaxLength: 2000,
                oldNullable: true);
        }
    }
}
