using Microsoft.EntityFrameworkCore.Migrations;

namespace RecipeHub.Infrastructure.Migrations
{
    // Only migration-owned table and column constants are accepted here.
    internal static class MySqlSchema
    {
        internal static void Execute(MigrationBuilder migration, string expression)
        {
            migration.Sql($"SET @recipe_schema_sql = {expression};");
            migration.Sql("PREPARE recipe_schema_statement FROM @recipe_schema_sql;");
            migration.Sql("EXECUTE recipe_schema_statement;");
            migration.Sql("DEALLOCATE PREPARE recipe_schema_statement;");
        }

        internal static string KeyType(string table) => $@"(
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{table}' AND COLUMN_NAME = 'Id')";

        internal static void AddColumnIfMissing(MigrationBuilder migration, string table, string column, string type)
        {
            Execute(migration, $@"IF(
                EXISTS(SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{table}')
                AND NOT EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()
                    AND TABLE_NAME = '{table}' AND COLUMN_NAME = '{column}'),
                'ALTER TABLE `{table}` ADD COLUMN `{column}` {type}', 'SELECT 1')");
        }
    }
}
