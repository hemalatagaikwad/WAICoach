using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using WaiCoach.Api.Data;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    [DbContext(typeof(WaiCoachDbContext))]
    [Migration("20261109150000_AddFeedbackQuestionReviews")]
    public partial class AddFeedbackQuestionReviews : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "QuestionReviewsResult",
                table: "Feedbacks",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuestionReviewsResult",
                table: "Feedbacks");
        }
    }
}
