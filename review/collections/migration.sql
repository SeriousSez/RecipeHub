-- Local proposal only. Review against the current production parent before any separately approved release.
-- MySQL DDL commits implicitly. This batch is not safe to rerun after partial application.
START TRANSACTION;

SET @recipe_schema_sql = CONCAT(
            'CREATE TABLE RecipeCollections (
                Id char(36) COLLATE ascii_general_ci PRIMARY KEY,
                OwnerId ', (
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'AspNetUsers' AND COLUMN_NAME = 'Id'), ' NOT NULL,
                Title varchar(100) NOT NULL, Slug varchar(80) NOT NULL,
                Description varchar(400) NOT NULL, Introduction text NOT NULL,
                Visibility varchar(10) NOT NULL, Cover mediumblob NULL, FeaturedPosition int NULL,
                CreatedUtc datetime(6) NOT NULL, ModifiedUtc datetime(6) NOT NULL,
                Version char(36) COLLATE ascii_general_ci NOT NULL,
                UNIQUE (OwnerId, Slug),
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4');

PREPARE recipe_schema_statement FROM @recipe_schema_sql;

EXECUTE recipe_schema_statement;

DEALLOCATE PREPARE recipe_schema_statement;

SET @recipe_schema_sql = CONCAT(
            'CREATE TABLE CollectionRecipes (
                CollectionId char(36) COLLATE ascii_general_ci NOT NULL,
                RecipeId ', (
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Recipes' AND COLUMN_NAME = 'Id'), ' NOT NULL,
                Position int NOT NULL,
                PRIMARY KEY (CollectionId, RecipeId), INDEX (CollectionId, Position),
                FOREIGN KEY (CollectionId) REFERENCES RecipeCollections(Id) ON DELETE CASCADE,
                FOREIGN KEY (RecipeId) REFERENCES Recipes(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4');

PREPARE recipe_schema_statement FROM @recipe_schema_sql;

EXECUTE recipe_schema_statement;

DEALLOCATE PREPARE recipe_schema_statement;

SET @recipe_schema_sql = CONCAT(
            'CREATE TABLE PrivateRecipes (
                RecipeId ', (
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Recipes' AND COLUMN_NAME = 'Id'), ' PRIMARY KEY,
                FOREIGN KEY (RecipeId) REFERENCES Recipes(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4');

PREPARE recipe_schema_statement FROM @recipe_schema_sql;

EXECUTE recipe_schema_statement;

DEALLOCATE PREPARE recipe_schema_statement;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261228193000_AddRecipeCollections', '6.0.36');

COMMIT;
