-- Solo añade tablas: durante un despliegue blue-green, la versión anterior sigue funcionando con este esquema.

-- Fallos de acceso por cuenta y origen (IP, navegador conocido, conjunto de desconocidos o segundo factor).
CREATE TABLE IF NOT EXISTS `intentos_acceso` (
  `UsuarioId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Origen` VARCHAR(80) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Fallos` INT NOT NULL,
  `Caduca` DATETIME(6) NOT NULL,
  PRIMARY KEY (`UsuarioId`, `Origen`),
  KEY `IX_intentos_Caduca` (`Caduca`),
  CONSTRAINT `FK_intentos_usuarios` FOREIGN KEY (`UsuarioId`) REFERENCES `usuarios` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `dispositivos` (
  `Hash` CHAR(64) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `UsuarioId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Expira` DATETIME(6) NOT NULL,
  PRIMARY KEY (`Hash`),
  KEY `IX_dispositivos_Usuario` (`UsuarioId`),
  KEY `IX_dispositivos_Expira` (`Expira`),
  CONSTRAINT `FK_dispositivos_usuarios` FOREIGN KEY (`UsuarioId`) REFERENCES `usuarios` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Reglas es una lista JSON.
CREATE TABLE IF NOT EXISTS `reglas` (
  `ProyectoId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Version` INT NOT NULL,
  `Reglas` LONGTEXT NOT NULL,
  PRIMARY KEY (`ProyectoId`),
  CONSTRAINT `FK_reglas_proyectos` FOREIGN KEY (`ProyectoId`) REFERENCES `proyectos` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Cambios es una lista JSON; los secretos van cifrados. Estado: 1 Pendiente, 2 Aprobada, 3 Rechazada, 4 Retirada.
CREATE TABLE IF NOT EXISTS `propuestas` (
  `Id` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `EntornoId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `VersionBase` INT NOT NULL,
  `Cambios` LONGTEXT NOT NULL,
  `Autor` VARCHAR(50) NOT NULL,
  `Responsable` VARCHAR(50) NOT NULL,
  `Comentario` VARCHAR(500) NULL,
  `Fecha` DATETIME(6) NOT NULL,
  `Estado` INT NOT NULL,
  `Revisor` VARCHAR(50) NULL,
  `FechaRevision` DATETIME(6) NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_propuestas_Entorno_Estado` (`EntornoId`, `Estado`),
  CONSTRAINT `FK_propuestas_entornos` FOREIGN KEY (`EntornoId`) REFERENCES `entornos` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Una fila por key, versión e IP, con contador. Sin claves foráneas: el registro sobrevive a la key.
CREATE TABLE IF NOT EXISTS `lecturas` (
  `ApiKeyId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `VersionBase` INT NOT NULL,
  `Version` INT NOT NULL,
  `Ip` VARCHAR(45) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Nombre` VARCHAR(100) NOT NULL,
  `Ambito` VARCHAR(101) NOT NULL,
  `Primera` DATETIME(6) NOT NULL,
  `Ultima` DATETIME(6) NOT NULL,
  `Veces` INT NOT NULL,
  PRIMARY KEY (`ApiKeyId`, `VersionBase`, `Version`, `Ip`),
  KEY `IX_lecturas_Ambito_Ultima` (`Ambito`, `Ultima`),
  KEY `IX_lecturas_Ultima` (`Ultima`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
