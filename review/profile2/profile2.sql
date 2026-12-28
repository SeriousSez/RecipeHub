START TRANSACTION;

ALTER TABLE ProfileSites ADD PublishedUtc datetime(6) NULL,
            ADD PreviousUtc datetime(6) NULL, ADD Archive mediumtext NULL, ADD Redirects text NULL;

ALTER TABLE ProfilePhotos ADD Alt varchar(240) NULL, ADD Caption varchar(500) NULL;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261228220000_AddProfileWebsites', '6.0.36');

COMMIT;
