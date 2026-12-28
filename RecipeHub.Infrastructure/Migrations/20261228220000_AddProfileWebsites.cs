using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations;

[DbContext(typeof(RecipeHubContext))]
[Migration(MigrationId)]
public sealed class AddProfileWebsites : Migration
{
    public const string MigrationId = "20261228220000_AddProfileWebsites";

    protected override void Up(MigrationBuilder migration)
    {
        migration.Sql(@"ALTER TABLE ProfileSites ADD PublishedUtc datetime(6) NULL,
            ADD PreviousUtc datetime(6) NULL, ADD Archive mediumtext NULL, ADD Redirects text NULL;");
        migration.Sql(@"ALTER TABLE ProfilePhotos ADD Alt varchar(240) NULL, ADD Caption varchar(500) NULL;");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql(@"CREATE TEMPORARY TABLE WebsiteRollbackGuard (
            populated int CONSTRAINT Reconcile_websites_before_downgrade CHECK (populated = 0));");
        migration.Sql(@"INSERT INTO WebsiteRollbackGuard SELECT EXISTS(SELECT 1 FROM ProfileSites)
            OR EXISTS(SELECT 1 FROM ProfilePhotos) OR EXISTS(SELECT 1 FROM RecipeCollections)
            OR EXISTS(SELECT 1 FROM PrivateRecipes) OR EXISTS(SELECT 1 FROM AssistantAccounts)
            OR EXISTS(SELECT 1 FROM AssistantDrafts) OR EXISTS(SELECT 1 FROM WeeklyMeals)
            OR EXISTS(SELECT 1 FROM ProviderUsage) OR EXISTS(SELECT 1 FROM ShoppingPreferences)
            OR EXISTS(SELECT 1 FROM ShoppingLists);");
        migration.Sql("DROP TEMPORARY TABLE WebsiteRollbackGuard;");
        migration.Sql("ALTER TABLE ProfilePhotos DROP Alt, DROP Caption;");
        migration.Sql("ALTER TABLE ProfileSites DROP PublishedUtc, DROP PreviousUtc, DROP Archive, DROP Redirects;");
    }
}
