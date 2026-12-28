using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations;

[DbContext(typeof(RecipeHubContext))]
[Migration(MigrationId)]
public sealed class AddProfileStudio : Migration
{
    public const string MigrationId = "20261228210000_AddProfileStudio";

    protected override void Up(MigrationBuilder migration)
    {
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE ProfileSites (
                OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL PRIMARY KEY,
                Version char(36) COLLATE ascii_general_ci NOT NULL,
                PublishedVersion char(36) COLLATE ascii_general_ci NULL,
                PreviousVersion char(36) COLLATE ascii_general_ci NULL,
                Draft mediumtext NOT NULL, Published mediumtext NULL, Previous mediumtext NULL,
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE ProfilePhotos (
                Id char(36) COLLATE ascii_general_ci PRIMARY KEY,
                OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL,
                CreatedUtc datetime(6) NOT NULL, Jpeg mediumblob NOT NULL,
                INDEX IX_ProfilePhotos_OwnerId (OwnerId),
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql(@"CREATE TEMPORARY TABLE StudioRollbackGuard (
            populated int CONSTRAINT Reconcile_studio_before_downgrade CHECK (populated = 0));");
        migration.Sql(@"INSERT INTO StudioRollbackGuard SELECT EXISTS(SELECT 1 FROM ProfileSites)
            OR EXISTS(SELECT 1 FROM ProfilePhotos) OR EXISTS(SELECT 1 FROM RecipeCollections)
            OR EXISTS(SELECT 1 FROM PrivateRecipes) OR EXISTS(SELECT 1 FROM AssistantAccounts)
            OR EXISTS(SELECT 1 FROM AssistantDrafts) OR EXISTS(SELECT 1 FROM WeeklyMeals)
            OR EXISTS(SELECT 1 FROM ProviderUsage) OR EXISTS(SELECT 1 FROM ShoppingPreferences)
            OR EXISTS(SELECT 1 FROM ShoppingLists);");
        migration.Sql("DROP TEMPORARY TABLE StudioRollbackGuard;");
        migration.Sql("DROP TABLE ProfilePhotos, ProfileSites;");
    }
}
