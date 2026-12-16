using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MySqlConnector;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Infrastructure;

// Run each scenario with its own empty disposable MySQL database. Never load appsettings.
var scenario = args.Single();
if (scenario is not ("fresh" or "upgrade")) throw new ArgumentException("Expected fresh or upgrade.");
var connection = new MySqlConnectionStringBuilder
{
    Server = "127.0.0.1",
    Port = uint.Parse(Environment.GetEnvironmentVariable("I18N_PORT") ?? throw new ArgumentException("Missing I18N_PORT")),
    Database = "recipe_i18n1",
    UserID = "recipe_it",
    Password = Environment.GetEnvironmentVariable("I18N_LOCAL_PASS") ?? throw new ArgumentException("Missing I18N_LOCAL_PASS")
};
var options = new DbContextOptionsBuilder<RecipeHubContext>()
    .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 0, 11))).Options;
await using var db = new RecipeHubContext(options);
await db.Database.OpenConnectionAsync();
using (var check = db.Database.GetDbConnection().CreateCommand())
{
    check.CommandText = "SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()";
    if (Convert.ToInt64(await check.ExecuteScalarAsync()) != 0)
        throw new InvalidOperationException("The test database must be empty.");
}

var migrator = db.GetService<IMigrator>();
var recipeId = Guid.NewGuid();
var imageId = Guid.NewGuid();
var fridgeId = Guid.NewGuid();
if (scenario == "upgrade")
{
    await migrator.MigrateAsync("20210731204153_AmountType");
    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Images (Id, Created) VALUES ({imageId}, NOW())");
    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Recipes (Id, Title, ImageId, Created) VALUES ({recipeId}, 'Original', {imageId}, NOW())");
    await migrator.MigrateAsync("20260820185912_AddRecipeCategoriesAndTags");

    // Reproduce MySQL's partially committed ingredient migration and a legacy fridge installation.
    await db.Database.ExecuteSqlRawAsync("ALTER TABLE Ingredients ADD Language longtext NULL");
    await db.Database.ExecuteSqlRawAsync("ALTER TABLE GroceryIngredients ADD Language longtext NULL");
    await db.Database.ExecuteSqlRawAsync("CREATE TABLE Fridges (Id char(36) COLLATE ascii_general_ci PRIMARY KEY, Name longtext, Purchased datetime(6), Retired datetime(6), UserId varchar(255), Created datetime(6))");
    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Fridges (Id, Name, Purchased, Retired, Created) VALUES ({fridgeId}, 'Saved', NOW(), NOW(), NOW())");
    await migrator.MigrateAsync("20260907110000_AddIngredientTaxonomy");
    db.RecipeTranslations.Add(new RecipeTranslation { Id = Guid.NewGuid(), RecipeId = recipeId, Language = "Danish", PayloadJson = "{\"Title\":\"Original\"}" });
    db.IngredientTranslations.Add(new IngredientTranslation { Id = Guid.NewGuid(), IngredientName = "Flour", Language = "Danish", TranslatedName = "Mel", Source = "Manual" });
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
}

await db.Database.MigrateAsync();
await db.Database.MigrateAsync();
if ((await db.Database.GetPendingMigrationsAsync()).Any()) throw new Exception("Unapplied migrations");
if (scenario == "upgrade")
{
    var recipe = await db.Recipes.Include(r => r.Image).SingleAsync();
    var saved = await db.RecipeTranslations.SingleAsync();
    var correction = await db.IngredientTranslations.SingleAsync();
    if (recipe.Id != recipeId || recipe.Title != "Original" || recipe.Image.Id != imageId ||
        saved.RecipeId != recipeId || saved.PayloadJson != "{\"Title\":\"Original\"}" ||
        correction.Source != "Manual" || correction.TranslatedName != "Mel" ||
        (await db.Fridges.SingleAsync(f => f.Id == fridgeId)).Name != "Saved")
        throw new Exception("Data changed during upgrade");
}

// Exercise every mapped table and column against the migrated schema.
using (var query = db.Database.GetDbConnection().CreateCommand())
{
    query.CommandText = "SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()";
    using var reader = await query.ExecuteReaderAsync();
    var columns = new HashSet<(string, string)>();
    while (await reader.ReadAsync()) columns.Add((reader.GetString(0), reader.GetString(1)));
    foreach (var table in db.Model.GetRelationalModel().Tables)
        foreach (var column in table.Columns)
            if (!columns.Contains((table.Name, column.Name)))
                throw new Exception($"Missing {table.Name}.{column.Name}");
}
Console.WriteLine($"{scenario} passed with {(await db.Database.GetAppliedMigrationsAsync()).Count()} migrations");
