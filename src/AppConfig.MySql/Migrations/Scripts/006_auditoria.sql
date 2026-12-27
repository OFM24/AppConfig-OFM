-- Una sola orden por fichero: si falla a medias, MySQL la deshace entera y se puede repetir.
ALTER TABLE `auditoria` ADD COLUMN `Ip` VARCHAR(45) NULL;
