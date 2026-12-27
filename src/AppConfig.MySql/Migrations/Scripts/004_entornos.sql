-- Una sola orden por fichero: si falla a medias, MySQL la deshace entera y se puede repetir.
ALTER TABLE `entornos` ADD COLUMN `Protegido` TINYINT(1) NOT NULL DEFAULT 0;
