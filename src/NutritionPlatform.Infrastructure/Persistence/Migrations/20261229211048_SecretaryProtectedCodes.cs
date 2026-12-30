using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NutritionPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SecretaryProtectedCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProtectedCode",
                table: "ActivationCodes",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProtectedCode",
                table: "ActivationCodes");
        }
    }
}
