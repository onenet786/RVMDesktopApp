IF DB_ID('RVMDB') IS NULL
    CREATE DATABASE RVMDB;
GO

USE RVMDB;
GO

IF OBJECT_ID('dbo.PointSettings', 'U') IS NULL
CREATE TABLE dbo.PointSettings
(
    PointSettingID INT IDENTITY PRIMARY KEY,
    BottleSize VARCHAR(20),
    MaterialType VARCHAR(20),
    Points INT,
    IsActive BIT DEFAULT 1
);

IF OBJECT_ID('dbo.BottleTransactions', 'U') IS NULL
CREATE TABLE dbo.BottleTransactions
(
    TransactionID INT IDENTITY PRIMARY KEY,
    TransactionDate DATETIME DEFAULT GETDATE(),
    BottleSize VARCHAR(20),
    MaterialType VARCHAR(20),
    PointsAwarded INT,
    IsAccepted BIT,
    MachineName VARCHAR(50) DEFAULT 'RVM-01'
);

IF NOT EXISTS (SELECT 1 FROM dbo.PointSettings)
INSERT INTO dbo.PointSettings (BottleSize, MaterialType, Points)
VALUES
    ('SMALL', 'PLASTIC', 5),
    ('MEDIUM', 'PLASTIC', 10),
    ('LARGE', 'PLASTIC', 15),
    ('SMALL', 'METAL', 0),
    ('MEDIUM', 'METAL', 0),
    ('LARGE', 'METAL', 0);
GO

CREATE OR ALTER PROCEDURE dbo.RVM_sp_GetPoints
    @BottleSize VARCHAR(20),
    @MaterialType VARCHAR(20)
AS
    SELECT TOP 1 Points
    FROM dbo.PointSettings
    WHERE BottleSize = @BottleSize
      AND MaterialType = @MaterialType
      AND IsActive = 1;
GO

CREATE OR ALTER PROCEDURE dbo.RVM_sp_SaveTransaction
    @BottleSize VARCHAR(20),
    @MaterialType VARCHAR(20),
    @PointsAwarded INT,
    @IsAccepted BIT
AS
    INSERT INTO dbo.BottleTransactions (BottleSize, MaterialType, PointsAwarded, IsAccepted)
    VALUES (@BottleSize, @MaterialType, @PointsAwarded, @IsAccepted);
GO