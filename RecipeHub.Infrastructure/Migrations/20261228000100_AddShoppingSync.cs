using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations
{
    [DbContext(typeof(RecipeHubContext))]
    [Migration(MigrationId)]
    public sealed class AddShoppingSync : Migration
    {
        public const string MigrationId = "20261228000100_AddShoppingSync";

        protected override void Up(MigrationBuilder migration)
        {
            // Existing installations differ in both width and collation of Identity keys.
            MySqlSchema.Execute(migration, $@"CONCAT(
                'CREATE TABLE ShoppingLists (
                    Id char(36) COLLATE ascii_general_ci PRIMARY KEY,
                    OwnerId ', {MySqlSchema.KeyType("AspNetUsers")}, ' NOT NULL UNIQUE,
                    Version bigint NOT NULL, CreatedUtc datetime(6) NOT NULL, ModifiedUtc datetime(6) NOT NULL,
                    FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4')");
            migration.Sql(@"CREATE TABLE ShoppingContributions (
                ListId char(36) COLLATE ascii_general_ci NOT NULL,
                ItemId char(36) COLLATE ascii_general_ci NOT NULL,
                IngredientId char(36) COLLATE ascii_general_ci,
                Name varchar(200) NOT NULL, Amount decimal(28,12) NOT NULL, AmountType varchar(48) NOT NULL,
                Source varchar(16) NOT NULL, SourceWeek char(10),
                SourceRecipeId char(36) COLLATE ascii_general_ci, RecipeIngredientId char(36) COLLATE ascii_general_ci,
                SourceRecipeTitle varchar(300), SourceRecipeCreator varchar(256), Occurrences text,
                Category varchar(100), Description text, OriginalCreated datetime(6),
                SnapshotId char(36) COLLATE ascii_general_ci, LineNumber int,
                Stamp char(36) COLLATE ascii_general_ci NOT NULL,
                CreatedUtc datetime(6) NOT NULL, ModifiedUtc datetime(6) NOT NULL, DeletedUtc datetime(6),
                PRIMARY KEY (ListId, ItemId), UNIQUE (ListId, SnapshotId, LineNumber),
                INDEX IX_ShoppingActive (ListId, DeletedUtc),
                FOREIGN KEY (ListId) REFERENCES ShoppingLists(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;");
            migration.Sql(@"CREATE TABLE ShoppingOperations (
                ListId char(36) COLLATE ascii_general_ci NOT NULL, OperationId char(36) COLLATE ascii_general_ci NOT NULL,
                Kind varchar(16) NOT NULL, RequestHash char(64) NOT NULL, Version bigint NOT NULL,
                SnapshotId char(36) COLLATE ascii_general_ci, Digest char(64), AcceptedLines text,
                CreatedUtc datetime(6) NOT NULL,
                PRIMARY KEY (ListId, OperationId), UNIQUE (ListId, SnapshotId), UNIQUE (ListId, Digest),
                FOREIGN KEY (ListId) REFERENCES ShoppingLists(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;");
        }

        protected override void Down(MigrationBuilder migration)
        {
            // Refuse to discard acknowledged data. Operational rollback leaves tables in place.
            migration.Sql(@"CREATE TEMPORARY TABLE ShoppingRollbackGuard (
                populated int CONSTRAINT Reconcile_shopping_data_before_downgrade CHECK (populated = 0));");
            migration.Sql("INSERT INTO ShoppingRollbackGuard SELECT EXISTS(SELECT 1 FROM ShoppingLists);");
            migration.Sql("DROP TEMPORARY TABLE ShoppingRollbackGuard;");
            migration.Sql("DROP TABLE ShoppingOperations, ShoppingContributions, ShoppingLists;");
        }
    }
}
