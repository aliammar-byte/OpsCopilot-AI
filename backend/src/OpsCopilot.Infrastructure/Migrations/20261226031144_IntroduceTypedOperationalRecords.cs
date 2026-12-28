using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsCopilot.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class IntroduceTypedOperationalRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Records_Kind",
                table: "Records",
                sql: "[Kind] IN ('department','employee','leave','product','supplier','purchase','expense','task','policy','document')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Records_Kind",
                table: "Records");
        }
    }
}
