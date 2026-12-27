-- Una sola orden por fichero: si falla a medias, MySQL la deshace entera y se puede repetir.
-- Alcance: 1 Lectura, 2 Escritura, 3 Flags.
ALTER TABLE `api_keys` ADD COLUMN `Alcance` INT NOT NULL DEFAULT 1, ADD COLUMN `Limite` VARCHAR(200) NULL;
