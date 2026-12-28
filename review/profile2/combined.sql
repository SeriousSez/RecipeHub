START TRANSACTION;

SET @recipe_schema_sql = CONCAT(
            'CREATE TABLE AssistantAccounts (
                OwnerId ', (
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'AspNetUsers' AND COLUMN_NAME = 'Id'), ' NOT NULL PRIMARY KEY,
                Preferences text, `Grant` text,
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4');

PREPARE recipe_schema_statement FROM @recipe_schema_sql;

EXECUTE recipe_schema_statement;

DEALLOCATE PREPARE recipe_schema_statement;

SET @recipe_schema_sql = CONCAT(
            'CREATE TABLE AssistantDrafts (
                OwnerId ', (
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'AspNetUsers' AND COLUMN_NAME = 'Id'), ' NOT NULL,
                OperationId char(36) COLLATE ascii_general_ci NOT NULL,
                GrantId char(36) COLLATE ascii_general_ci NOT NULL,
                ExpiresUtc datetime(6) NOT NULL, Approved tinyint(1) NOT NULL,
                Document longtext NOT NULL,
                PRIMARY KEY (OwnerId, OperationId), INDEX IX_AssistantDrafts_ExpiresUtc (ExpiresUtc),
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4');

PREPARE recipe_schema_statement FROM @recipe_schema_sql;

EXECUTE recipe_schema_statement;

DEALLOCATE PREPARE recipe_schema_statement;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261228000400_AddAssistant', '6.0.36');

COMMIT;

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

START TRANSACTION;

SET @recipe_schema_sql = CONCAT(
            'CREATE TABLE ProfileSites (
                OwnerId ', (
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'AspNetUsers' AND COLUMN_NAME = 'Id'), ' NOT NULL PRIMARY KEY,
                Version char(36) COLLATE ascii_general_ci NOT NULL,
                PublishedVersion char(36) COLLATE ascii_general_ci NULL,
                PreviousVersion char(36) COLLATE ascii_general_ci NULL,
                Draft mediumtext NOT NULL, Published mediumtext NULL, Previous mediumtext NULL,
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4');

PREPARE recipe_schema_statement FROM @recipe_schema_sql;

EXECUTE recipe_schema_statement;

DEALLOCATE PREPARE recipe_schema_statement;

SET @recipe_schema_sql = CONCAT(
            'CREATE TABLE ProfilePhotos (
                Id char(36) COLLATE ascii_general_ci PRIMARY KEY,
                OwnerId ', (
            SELECT CONCAT(COLUMN_TYPE, ' CHARACTER SET ', CHARACTER_SET_NAME, ' COLLATE ', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'AspNetUsers' AND COLUMN_NAME = 'Id'), ' NOT NULL,
                CreatedUtc datetime(6) NOT NULL, Jpeg mediumblob NOT NULL,
                INDEX IX_ProfilePhotos_OwnerId (OwnerId),
                FOREIGN KEY (OwnerId) REFERENCES AspNetUsers(Id) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4');

PREPARE recipe_schema_statement FROM @recipe_schema_sql;

EXECUTE recipe_schema_statement;

DEALLOCATE PREPARE recipe_schema_statement;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261228210000_AddProfileStudio', '6.0.36');

COMMIT;

START TRANSACTION;

ALTER TABLE ProfileSites ADD PublishedUtc datetime(6) NULL,
            ADD PreviousUtc datetime(6) NULL, ADD Archive mediumtext NULL, ADD Redirects text NULL;

ALTER TABLE ProfilePhotos ADD Alt varchar(240) NULL, ADD Caption varchar(500) NULL;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261228220000_AddProfileWebsites', '6.0.36');

COMMIT;
