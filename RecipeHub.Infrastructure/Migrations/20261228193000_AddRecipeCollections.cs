using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations;

[DbContext(typeof(RecipeHubContext))]
[Migration(MigrationId)]
public sealed class AddRecipeCollections : Migration
{
    public const string MigrationId = "20261228193000_AddRecipeCollections";

    protected override void Up(MigrationBuilder migration)
    {
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE RecipeCollections (
                Id char(36) COLLATE ascii_general_ci PRIMARY KEY,
                OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL,
                Title varchar(100) NOT NULL, Slug varchar(80) NOT NULL,
                Description varchar(400) NOT NULL, Introduction text NOT NULL,
                Visibility varchar(10) NOT NULL, Cover mediumblob NULL, FeaturedPosition int NULL,
                CreatedUtc datetime(6) NOT NULL, ModifiedUtc datetime(6) NOT NULL,
                Version char(36) COLLATE ascii_general_ci NOT NULL,
                UNIQUE (OwnerId, Slug),
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE CollectionRecipes (
                CollectionId char(36) COLLATE ascii_general_ci NOT NULL,
                RecipeId ', {MySqlSchema.KeyType("Recipes")}, ' NOT NULL,
                Position int NOT NULL,
                PRIMARY KEY (CollectionId, RecipeId), INDEX (CollectionId, Position),
                FOREIGN KEY (CollectionId) REFERENCES RecipeCollections(Id) ON DELETE CASCADE,
                FOREIGN KEY (RecipeId) REFERENCES Recipes(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE PrivateRecipes (
                RecipeId ', {MySqlSchema.KeyType("Recipes")}, ' PRIMARY KEY,
                FOREIGN KEY (RecipeId) REFERENCES Recipes(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql(@"CREATE TEMPORARY TABLE CollectionRollbackGuard (
            populated int CONSTRAINT Reconcile_collections_before_downgrade CHECK (populated = 0));");
        migration.Sql(@"INSERT INTO CollectionRollbackGuard SELECT EXISTS(SELECT 1 FROM RecipeCollections)
            OR EXISTS(SELECT 1 FROM PrivateRecipes) OR EXISTS(SELECT 1 FROM ShoppingLists)
            OR EXISTS(SELECT 1 FROM WeeklyMeals) OR EXISTS(SELECT 1 FROM ProviderUsage)
            OR EXISTS(SELECT 1 FROM ShoppingPreferences);");
        migration.Sql("DROP TEMPORARY TABLE CollectionRollbackGuard;");
        migration.Sql("DROP TABLE CollectionRecipes, RecipeCollections, PrivateRecipes;");
    }
}
