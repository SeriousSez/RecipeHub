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
