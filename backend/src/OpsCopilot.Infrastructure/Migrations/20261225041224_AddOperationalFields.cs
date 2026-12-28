using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsCopilot.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOperationalFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "Records",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactEmail",
                table: "Records",
                type: "nvarchar(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DueOn",
                table: "Records",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndOn",
                table: "Records",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "OccurredOn",
                table: "Records",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReorderLevel",
                table: "Records",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartOn",
                table: "Records",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Records_WorkspaceId_Kind_Code",
                table: "Records",
                columns: new[] { "WorkspaceId", "Kind", "Code" },
                unique: true,
                filter: "[Code] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Records_WorkspaceId_Kind_Code",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "ContactEmail",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "DueOn",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "EndOn",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "OccurredOn",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "ReorderLevel",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "StartOn",
                table: "Records");
        }
    }
}
