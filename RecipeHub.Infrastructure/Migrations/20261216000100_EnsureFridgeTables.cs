using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations
{
    [DbContext(typeof(RecipeHubContext))]
    [Migration("20261216000100_EnsureFridgeTables")]
    public sealed class EnsureFridgeTables : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The original fridge tables existed in some environments without a creation migration.
            MySqlSchema.Execute(migrationBuilder, $@"CONCAT(
                'CREATE TABLE IF NOT EXISTS `Fridges` (
                    `Id` char(36) COLLATE ascii_general_ci NOT NULL PRIMARY KEY,
                    `Name` longtext NULL,
                    `Purchased` datetime(6) NOT NULL,
                    `Retired` datetime(6) NOT NULL,
                    `UserId` ', {MySqlSchema.KeyType("AspNetUsers")}, ' NULL,
                    `Created` datetime(6) NOT NULL,
                    INDEX IX_Fridges_UserId (UserId),
                    CONSTRAINT FK_Fridges_AspNetUsers_UserId FOREIGN KEY (UserId) REFERENCES AspNetUsers(Id)
                ) CHARACTER SET utf8mb4')");
            MySqlSchema.Execute(migrationBuilder, $@"CONCAT(
                'CREATE TABLE IF NOT EXISTS `FridgeGroceries` (
                    `Id` char(36) COLLATE ascii_general_ci NOT NULL PRIMARY KEY,
                    `Name` longtext NULL,
                    `Description` longtext NULL,
                    `Amount` decimal(65,30) NOT NULL,
                    `AmountType` longtext NULL,
                    `PurchaseDate` datetime(6) NOT NULL,
                    `ExpirationDate` datetime(6) NOT NULL,
                    `ImageId` ', {MySqlSchema.KeyType("Images")}, ' NULL,
                    `FridgeId` ', {MySqlSchema.KeyType("Fridges")}, ' NOT NULL,
                    `Created` datetime(6) NOT NULL,
                    INDEX IX_FridgeGroceries_ImageId (ImageId),
                    INDEX IX_FridgeGroceries_FridgeId (FridgeId),
                    CONSTRAINT FK_FridgeGroceries_Fridges_FridgeId FOREIGN KEY (FridgeId) REFERENCES Fridges(Id) ON DELETE CASCADE,
                    CONSTRAINT FK_FridgeGroceries_Images_ImageId FOREIGN KEY (ImageId) REFERENCES Images(Id)
                ) CHARACTER SET utf8mb4')");

            foreach (var table in new[] { "Fridges", "FridgeGroceries" })
                MySqlSchema.AddColumnIfMissing(migrationBuilder, table, "LastUpdated", "datetime(6) NULL");
            foreach (var column in new[] { "Language", "CanonicalName", "Category", "Subcategory", "OpenFoodFactsId" })
                MySqlSchema.AddColumnIfMissing(migrationBuilder, "FridgeGroceries", column, "longtext CHARACTER SET utf8mb4 NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The tables and columns may have existed before this migration. Keep their contents.
        }
    }
}
