-- Client item #22: role-wise permission setting (Admin / Support / API User / Retailer).
-- One row per role per module (module keys live in Infrastructure/Permissions.cs).
-- No row = the role keeps the access the code gives it, so nothing changes until the
-- Super Admin saves the Role Permission page. Super Admin is never restricted. Safe to re-run.

IF OBJECT_ID('RolePermission', 'U') IS NULL
BEGIN
    CREATE TABLE RolePermission
    (
        RoleId      TINYINT     NOT NULL,
        ModuleKey   VARCHAR(50) NOT NULL,
        CanView     BIT         NOT NULL CONSTRAINT DF_RolePermission_CanView DEFAULT (0),
        CanEdit     BIT         NOT NULL CONSTRAINT DF_RolePermission_CanEdit DEFAULT (0),
        UpdatedById INT         NULL,
        UpdatedDate DATETIME2   NOT NULL CONSTRAINT DF_RolePermission_UpdatedDate DEFAULT (GETDATE()),
        CONSTRAINT PK_RolePermission PRIMARY KEY (RoleId, ModuleKey)
    );
END
GO
