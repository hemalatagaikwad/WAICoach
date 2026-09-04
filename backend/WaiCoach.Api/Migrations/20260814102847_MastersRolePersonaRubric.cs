using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    /// <inheritdoc />
    public partial class MastersRolePersonaRubric : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PersonaId",
                table: "Scenarios",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RubricId",
                table: "Scenarios",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Roles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false, defaultValue: ""),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Roles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Personas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    CommunicationStyle = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false, defaultValue: ""),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Personas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Personas_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Rubrics",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false, defaultValue: ""),
                    RulesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rubrics", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Rubrics_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "Description", "IsActive", "Name" },
                values: new object[] { new Guid("44444444-4444-4444-4444-444444444444"), "Leads customer engagements and project kickoffs.", true, "Project Manager" });

            migrationBuilder.UpdateData(
                table: "Scenarios",
                keyColumn: "Id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222222"),
                columns: new[] { "PersonaId", "RubricId" },
                values: new object[] { new Guid("55555555-5555-5555-5555-555555555555"), new Guid("66666666-6666-6666-6666-666666666666") });

            migrationBuilder.InsertData(
                table: "Personas",
                columns: new[] { "Id", "CommunicationStyle", "Description", "IsActive", "Name", "RoleId", "Title" },
                values: new object[] { new Guid("55555555-5555-5555-5555-555555555555"), "Supportive, professional, patient", "Supportive, professional, and patient. Cautiously optimistic after a poor prior vendor experience.", true, "John Smith", new Guid("44444444-4444-4444-4444-444444444444"), "VP of Technology" });

            migrationBuilder.InsertData(
                table: "Rubrics",
                columns: new[] { "Id", "Description", "IsActive", "Name", "RoleId", "RulesJson" },
                values: new object[] { new Guid("66666666-6666-6666-6666-666666666666"), "Default scoring rubric for Project Manager kickoff scenarios.", true, "Project Kickoff Golden Rules", new Guid("44444444-4444-4444-4444-444444444444"), "[\"Listen before pitching.\",\"Translate the delivery model into business language.\",\"Confirm next steps.\"]" });

            migrationBuilder.CreateIndex(
                name: "IX_Scenarios_PersonaId",
                table: "Scenarios",
                column: "PersonaId");

            migrationBuilder.CreateIndex(
                name: "IX_Scenarios_RubricId",
                table: "Scenarios",
                column: "RubricId");

            migrationBuilder.CreateIndex(
                name: "IX_Personas_RoleId",
                table: "Personas",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_Roles_Name",
                table: "Roles",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Rubrics_RoleId",
                table: "Rubrics",
                column: "RoleId");

            migrationBuilder.AddForeignKey(
                name: "FK_Scenarios_Personas_PersonaId",
                table: "Scenarios",
                column: "PersonaId",
                principalTable: "Personas",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Scenarios_Rubrics_RubricId",
                table: "Scenarios",
                column: "RubricId",
                principalTable: "Rubrics",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Scenarios_Personas_PersonaId",
                table: "Scenarios");

            migrationBuilder.DropForeignKey(
                name: "FK_Scenarios_Rubrics_RubricId",
                table: "Scenarios");

            migrationBuilder.DropTable(
                name: "Personas");

            migrationBuilder.DropTable(
                name: "Rubrics");

            migrationBuilder.DropTable(
                name: "Roles");

            migrationBuilder.DropIndex(
                name: "IX_Scenarios_PersonaId",
                table: "Scenarios");

            migrationBuilder.DropIndex(
                name: "IX_Scenarios_RubricId",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "PersonaId",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "RubricId",
                table: "Scenarios");
        }
    }
}
