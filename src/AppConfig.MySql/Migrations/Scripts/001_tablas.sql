-- Todas las fechas se guardan en UTC.
CREATE TABLE IF NOT EXISTS `usuarios` (
  `Id` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Nombre` VARCHAR(50) NOT NULL,
  `PasswordHash` VARCHAR(255) NOT NULL,
  `EsAdmin` TINYINT(1) NOT NULL DEFAULT 0,
  `Activo` TINYINT(1) NOT NULL DEFAULT 1,
  `Fallos` INT NOT NULL DEFAULT 0,
  `BloqueadoHasta` DATETIME(6) NULL,
  `FechaCreado` DATETIME(6) NOT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `UX_usuarios_Nombre` (`Nombre`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Solo se guarda el hash: quien lea la tabla no puede usar las sesiones.
CREATE TABLE IF NOT EXISTS `sesiones` (
  `Hash` CHAR(64) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `UsuarioId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Expira` DATETIME(6) NOT NULL,
  PRIMARY KEY (`Hash`),
  KEY `IX_sesiones_Usuario` (`UsuarioId`),
  KEY `IX_sesiones_Expira` (`Expira`),
  CONSTRAINT `FK_sesiones_usuarios` FOREIGN KEY (`UsuarioId`) REFERENCES `usuarios` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `proyectos` (
  `Id` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Clave` VARCHAR(50) NOT NULL,
  `Nombre` VARCHAR(100) NOT NULL,
  `FechaCreado` DATETIME(6) NOT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `UX_proyectos_Clave` (`Clave`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `entornos` (
  `Id` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `ProyectoId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Nombre` VARCHAR(50) NOT NULL,
  `Orden` INT NOT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `UX_entornos_Proyecto_Nombre` (`ProyectoId`, `Nombre`),
  CONSTRAINT `FK_entornos_proyectos` FOREIGN KEY (`ProyectoId`) REFERENCES `proyectos` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Nivel: 1 Lector, 2 Editor.
CREATE TABLE IF NOT EXISTS `permisos` (
  `UsuarioId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `EntornoId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Nivel` INT NOT NULL,
  PRIMARY KEY (`UsuarioId`, `EntornoId`),
  KEY `IX_permisos_Entorno` (`EntornoId`),
  CONSTRAINT `FK_permisos_usuarios` FOREIGN KEY (`UsuarioId`) REFERENCES `usuarios` (`Id`) ON DELETE CASCADE,
  CONSTRAINT `FK_permisos_entornos` FOREIGN KEY (`EntornoId`) REFERENCES `entornos` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Configuración vigente. Entradas es una lista JSON; los secretos van cifrados.
CREATE TABLE IF NOT EXISTS `configuraciones` (
  `EntornoId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Version` INT NOT NULL,
  `Entradas` LONGTEXT NOT NULL,
  PRIMARY KEY (`EntornoId`),
  CONSTRAINT `FK_configuraciones_entornos` FOREIGN KEY (`EntornoId`) REFERENCES `entornos` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Copia completa de cada versión. La aplicación solo inserta: nunca modifica una fila.
CREATE TABLE IF NOT EXISTS `versiones` (
  `EntornoId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Numero` INT NOT NULL,
  `Entradas` LONGTEXT NOT NULL,
  `Autor` VARCHAR(50) NOT NULL,
  `Comentario` VARCHAR(500) NULL,
  `Fecha` DATETIME(6) NOT NULL,
  PRIMARY KEY (`EntornoId`, `Numero`),
  CONSTRAINT `FK_versiones_entornos` FOREIGN KEY (`EntornoId`) REFERENCES `entornos` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `api_keys` (
  `Id` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `EntornoId` CHAR(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Nombre` VARCHAR(100) NOT NULL,
  `Hash` CHAR(64) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `Pista` VARCHAR(20) NOT NULL,
  `Autor` VARCHAR(50) NOT NULL,
  `FechaCreado` DATETIME(6) NOT NULL,
  `Expira` DATETIME(6) NULL,
  `RevocadaEn` DATETIME(6) NULL,
  `UltimoUso` DATETIME(6) NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `UX_api_keys_Hash` (`Hash`),
  KEY `IX_api_keys_Entorno` (`EntornoId`),
  CONSTRAINT `FK_api_keys_entornos` FOREIGN KEY (`EntornoId`) REFERENCES `entornos` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Sin claves foráneas a propósito: el registro sobrevive a lo que describe.
CREATE TABLE IF NOT EXISTS `auditoria` (
  `Id` BIGINT NOT NULL AUTO_INCREMENT,
  `Autor` VARCHAR(50) NOT NULL,
  `Accion` VARCHAR(50) NOT NULL,
  `Ambito` VARCHAR(101) NULL,
  `Detalle` VARCHAR(500) NULL,
  `Fecha` DATETIME(6) NOT NULL,
  PRIMARY KEY (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
