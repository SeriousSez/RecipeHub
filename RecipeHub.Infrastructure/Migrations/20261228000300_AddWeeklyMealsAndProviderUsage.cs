using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations;

[DbContext(typeof(RecipeHubContext))]
[Migration(MigrationId)]
public sealed class AddWeeklyMealsAndProviderUsage : Migration
{
    public const string MigrationId = "20261228000300_AddWeeklyMealsAndProviderUsage";

    protected override void Up(MigrationBuilder migration)
    {
        MySqlSchema.Execute(migration, $@"CONCAT(
            'CREATE TABLE WeeklyMeals (
                Id char(36) COLLATE ascii_general_ci PRIMARY KEY,
                OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL,
                PlannedDate datetime(6) NOT NULL, MealSlot varchar(16) NOT NULL,
                Document longtext NOT NULL,
                UNIQUE (OwnerId, PlannedDate, MealSlot),
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
        // Operational counters use an atomic SQL reservation, outside the EF entity model.
        migration.Sql(@"CREATE TABLE ProviderUsage (
            Pool varchar(64) CHARACTER SET ascii NOT NULL,
            Period int NOT NULL, Used bigint NOT NULL DEFAULT 0,
            DayStart date NULL, DayUsed bigint NOT NULL DEFAULT 0,
            MinuteStart bigint NULL, MinuteUsed int NOT NULL DEFAULT 0,
            PRIMARY KEY (Pool, Period)
        ) ENGINE=InnoDB;");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql(@"CREATE TEMPORARY TABLE WeeklyRollbackGuard (
            populated int CONSTRAINT Reconcile_week_before_downgrade CHECK (populated = 0));");
        migration.Sql(@"INSERT INTO WeeklyRollbackGuard SELECT EXISTS(SELECT 1 FROM WeeklyMeals)
            OR EXISTS(SELECT 1 FROM ProviderUsage) OR EXISTS(SELECT 1 FROM ShoppingPreferences)
            OR EXISTS(SELECT 1 FROM ShoppingLists);");
        migration.Sql("DROP TEMPORARY TABLE WeeklyRollbackGuard;");
        migration.Sql("DROP TABLE ProviderUsage, WeeklyMeals;");
    }
}
