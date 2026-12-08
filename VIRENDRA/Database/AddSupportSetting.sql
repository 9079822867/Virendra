-- Support contact shown to every user (profile menu > Support), edited by SuperAdmin/Admin on the same page.
-- One settings row (Id = 1). Empty values fall back to Web.config Site:Email / Site:Phone / Site:WhatsApp.
IF OBJECT_ID('dbo.SupportSetting', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportSetting
    (
        Id           INT            NOT NULL CONSTRAINT PK_SupportSetting PRIMARY KEY CONSTRAINT CK_SupportSetting_One CHECK (Id = 1),
        Email        NVARCHAR(150)  NULL,
        Mobile       VARCHAR(20)    NULL,
        WhatsApp     VARCHAR(20)    NULL,
        SupportHours NVARCHAR(150)  NULL,
        Note         NVARCHAR(500)  NULL,          -- short message shown under the contacts
        UpdatedById  INT            NULL,
        UpdatedDate  DATETIME       NULL
    );
    INSERT INTO dbo.SupportSetting (Id) VALUES (1);
END
GO
