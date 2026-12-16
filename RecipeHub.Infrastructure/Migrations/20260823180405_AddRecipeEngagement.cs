using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RecipeHub.Infrastructure.Migrations
{
    public partial class AddRecipeEngagement : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Older hosted schemas and clean databases use different collations for their IDs.
            MySqlSchema.Execute(migrationBuilder, $@"CONCAT(
                'CREATE TABLE `RecipeRatings` (
                    `Id` char(36) COLLATE ascii_general_ci NOT NULL PRIMARY KEY,
                    `RecipeId` ', {MySqlSchema.KeyType("Recipes")}, ' NOT NULL,
                    `UserId` ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL,
                    `Rating` int NULL,
                    `Created` datetime(6) NOT NULL,
                    CONSTRAINT `FK_RecipeRatings_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE,
                    CONSTRAINT `FK_RecipeRatings_Recipes_RecipeId` FOREIGN KEY (`RecipeId`) REFERENCES `Recipes` (`Id`) ON DELETE CASCADE
                ) CHARACTER SET utf8mb4')");

            migrationBuilder.CreateIndex(
                name: "IX_RecipeRatings_RecipeId_UserId",
                table: "RecipeRatings",
                columns: new[] { "RecipeId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecipeRatings_UserId",
                table: "RecipeRatings",
                column: "UserId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecipeRatings");
        }
    }
}
