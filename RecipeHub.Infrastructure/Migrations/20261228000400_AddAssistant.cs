using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations;

[DbContext(typeof(RecipeHubContext))]
[Migration(MigrationId)]
public sealed class AddAssistant : Migration
{
    public const string MigrationId = "20261228000400_AddAssistant";

    protected override void Up(MigrationBuilder migration)
    {
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE AssistantAccounts (
                OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL PRIMARY KEY,
                Preferences text, `Grant` text,
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE AssistantDrafts (
                OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL,
                OperationId char(36) COLLATE ascii_general_ci NOT NULL,
                GrantId char(36) COLLATE ascii_general_ci NOT NULL,
                ExpiresUtc datetime(6) NOT NULL, Approved tinyint(1) NOT NULL,
                Document longtext NOT NULL,
                PRIMARY KEY (OwnerId, OperationId), INDEX IX_AssistantDrafts_ExpiresUtc (ExpiresUtc),
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql(@"CREATE TEMPORARY TABLE AssistantRollbackGuard (
            populated int CONSTRAINT Reconcile_assistant_before_downgrade CHECK (populated = 0));");
        migration.Sql(@"INSERT INTO AssistantRollbackGuard SELECT EXISTS(SELECT 1 FROM AssistantAccounts)
            OR EXISTS(SELECT 1 FROM AssistantDrafts) OR EXISTS(SELECT 1 FROM WeeklyMeals)
            OR EXISTS(SELECT 1 FROM ProviderUsage) OR EXISTS(SELECT 1 FROM ShoppingPreferences)
            OR EXISTS(SELECT 1 FROM ShoppingLists);");
        migration.Sql("DROP TEMPORARY TABLE AssistantRollbackGuard;");
        migration.Sql("DROP TABLE AssistantDrafts, AssistantAccounts;");
    }
}
