-- Una sola orden por fichero: si falla a medias, MySQL la deshace entera y se puede repetir.
-- Fallos y BloqueadoHasta ya no se usan. Se quitarán más adelante, cuando ninguna versión desplegada los lea.
ALTER TABLE `usuarios`
  ADD COLUMN `SsoId` VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL,
  ADD COLUMN `TotpCifrado` VARCHAR(255) NULL,
  ADD COLUMN `TieneSegundoFactor` TINYINT(1) NOT NULL DEFAULT 0,
  ADD COLUMN `TotpUltimoPaso` BIGINT NULL,
  ADD COLUMN `Recuperacion` VARCHAR(1000) NULL,
  ADD UNIQUE KEY `UX_usuarios_SsoId` (`SsoId`);
