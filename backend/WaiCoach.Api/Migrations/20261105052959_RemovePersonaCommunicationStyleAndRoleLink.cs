using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WaiCoach.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemovePersonaCommunicationStyleAndRoleLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Personas_Roles_RoleId",
                table: "Personas");

            migrationBuilder.DropIndex(
                name: "IX_Personas_RoleId",
                table: "Personas");

            migrationBuilder.DropColumn(
                name: "CommunicationStyle",
                table: "Scenarios");

            migrationBuilder.DropColumn(
                name: "CommunicationStyle",
                table: "Personas");

            migrationBuilder.DropColumn(
                name: "RoleId",
                table: "Personas");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CommunicationStyle",
                table: "Scenarios",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CommunicationStyle",
                table: "Personas",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "RoleId",
                table: "Personas",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "Personas",
                keyColumn: "Id",
                keyValue: new Guid("55555555-5555-5555-5555-555555555555"),
                columns: new[] { "CommunicationStyle", "RoleId" },
                values: new object[] { "Supportive, professional, patient", new Guid("44444444-4444-4444-4444-444444444444") });

            migrationBuilder.UpdateData(
                table: "Scenarios",
                keyColumn: "Id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222222"),
                column: "CommunicationStyle",
                value: "Supportive, professional, patient");

            migrationBuilder.CreateIndex(
                name: "IX_Personas_RoleId",
                table: "Personas",
                column: "RoleId");

            migrationBuilder.AddForeignKey(
                name: "FK_Personas_Roles_RoleId",
                table: "Personas",
                column: "RoleId",
                principalTable: "Roles",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
