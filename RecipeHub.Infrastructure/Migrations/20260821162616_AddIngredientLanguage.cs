using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RecipeHub.Infrastructure.Migrations
{
    public partial class AddIngredientLanguage : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Some installations have no fridge tables. MySQL may also have committed
            // the first two ALTERs before a previous migration attempt failed.
            foreach (var table in new[] { "Ingredients", "GroceryIngredients", "FridgeGroceries" })
                MySqlSchema.AddColumnIfMissing(migrationBuilder, table, "Language", "longtext CHARACTER SET utf8mb4 NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Language",
                table: "Ingredients");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "GroceryIngredients");

            MySqlSchema.Execute(migrationBuilder,
                "IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'FridgeGroceries' AND COLUMN_NAME = 'Language'), 'ALTER TABLE FridgeGroceries DROP COLUMN Language', 'SELECT 1')");
        }
    }
}
