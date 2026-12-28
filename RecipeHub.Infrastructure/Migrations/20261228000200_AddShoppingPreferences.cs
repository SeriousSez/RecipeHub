using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations;

[DbContext(typeof(RecipeHubContext))]
[Migration(MigrationId)]
public sealed class AddShoppingPreferences : Migration
{
    public const string MigrationId = "20261228000200_AddShoppingPreferences";

    protected override void Up(MigrationBuilder migration)
    {
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE ShoppingPreferences (
                OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL PRIMARY KEY,
                Document text NOT NULL,
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql(@"CREATE TEMPORARY TABLE PreferenceRollbackGuard (
            populated int CONSTRAINT Reconcile_preferences_before_downgrade CHECK (populated = 0));");
        migration.Sql("INSERT INTO PreferenceRollbackGuard SELECT EXISTS(SELECT 1 FROM ShoppingPreferences) OR EXISTS(SELECT 1 FROM ShoppingLists);");
        migration.Sql("DROP TEMPORARY TABLE PreferenceRollbackGuard;");
        migration.Sql("DROP TABLE ShoppingPreferences;");
    }
}
