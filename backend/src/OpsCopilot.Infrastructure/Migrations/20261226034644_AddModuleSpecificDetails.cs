using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsCopilot.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddModuleSpecificDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Records",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CostCenter",
                table: "Records",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JobTitle",
                table: "Records",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NeededOn",
                table: "Records",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                table: "Records",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                table: "Records",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "Records",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "Records",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "CostCenter",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "JobTitle",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "NeededOn",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "Phone",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "Records");
        }
    }
}
