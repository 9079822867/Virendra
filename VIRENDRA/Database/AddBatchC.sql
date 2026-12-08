-- Batch C (client items 5/20, 18): notification photo + every-login popup, vendor KYC documents,
-- vendor-wise circle codes. Safe to re-run.

-- #5/20 Notification banner/photo, and "show on every login"
IF COL_LENGTH('PortalNotification', 'ImagePath') IS NULL
    ALTER TABLE PortalNotification ADD ImagePath NVARCHAR(300) NULL;
GO
IF COL_LENGTH('PortalNotification', 'ShowEveryLogin') IS NULL
    ALTER TABLE PortalNotification ADD ShowEveryLogin BIT NOT NULL
        CONSTRAINT DF_PortalNotification_ShowEveryLogin DEFAULT (0);
GO

-- #18 Vendor KYC documents (files live under ~/Uploads/VendorDocs)
IF OBJECT_ID('VendorDocument', 'U') IS NULL
BEGIN
    CREATE TABLE VendorDocument
    (
        Id         INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_VendorDocument PRIMARY KEY,
        ApiId      INT           NOT NULL CONSTRAINT FK_VendorDocument_ApiSource REFERENCES ApiSource(Id),
        DocType    VARCHAR(50)   NOT NULL,
        FilePath   VARCHAR(300)  NOT NULL,
        FileName   NVARCHAR(200) NULL,
        Remark     NVARCHAR(300) NULL,
        AddedDate  DATETIME2     NOT NULL CONSTRAINT DF_VendorDocument_AddedDate DEFAULT (GETDATE()),
        AddedById  INT           NULL
    );
    CREATE INDEX IX_VendorDocument_ApiId ON VendorDocument(ApiId);
END
GO

-- #18 Vendor-wise circle code (read by usp_RechargeCreate → @CircleCode / @CircleExtraUrl / @CircleExtraData)
IF OBJECT_ID('CircleCode', 'U') IS NULL
BEGIN
    CREATE TABLE CircleCode
    (
        Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CircleCode PRIMARY KEY,
        ApiId        INT          NOT NULL CONSTRAINT FK_CircleCode_ApiSource REFERENCES ApiSource(Id),
        CircleId     INT          NOT NULL CONSTRAINT FK_CircleCode_Circle REFERENCES Circle(Id),
        CircleCode   VARCHAR(100) NULL,
        ExtraUrl     VARCHAR(100) NULL,
        ExtraUrlData VARCHAR(100) NULL,
        UpdatedDate  DATETIME2    NOT NULL CONSTRAINT DF_CircleCode_UpdatedDate DEFAULT (GETDATE()),
        UpdatedById  INT          NULL,
        CONSTRAINT UQ_CircleCode_Api_Circle UNIQUE (ApiId, CircleId)
    );
END
GO
