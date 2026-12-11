-- Client change #18: Email API setting (Setup > Email Settings), like SMS Settings.
-- One settings row (Id = 1) holding the SMTP account mail is sent from, and a log of every mail sent.
-- Safe to run more than once.
IF OBJECT_ID('dbo.EmailSetting', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmailSetting
    (
        Id          INT            NOT NULL CONSTRAINT PK_EmailSetting PRIMARY KEY CONSTRAINT CK_EmailSetting_One CHECK (Id = 1),
        IsEnabled   BIT            NOT NULL CONSTRAINT DF_EmailSetting_Enabled DEFAULT (0),
        Provider    VARCHAR(30)    NULL,          -- Gmail / Zoho / SendGrid / Brevo / Custom (preset used)
        SmtpHost    NVARCHAR(200)  NULL,
        SmtpPort    INT            NOT NULL CONSTRAINT DF_EmailSetting_Port DEFAULT (587),
        UseSsl      BIT            NOT NULL CONSTRAINT DF_EmailSetting_Ssl DEFAULT (1),
        Username    NVARCHAR(200)  NULL,
        Password    NVARCHAR(300)  NULL,          -- app password / API key; never shown on the page
        FromEmail   NVARCHAR(200)  NULL,
        FromName    NVARCHAR(100)  NULL,
        ReplyTo     NVARCHAR(200)  NULL,
        UpdatedById INT            NULL,
        UpdatedDate DATETIME       NULL
    );
    INSERT INTO dbo.EmailSetting (Id) VALUES (1);
END
GO

IF OBJECT_ID('dbo.EmailLog', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmailLog
    (
        Id         BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmailLog PRIMARY KEY,
        UserId     INT            NULL,
        ToEmail    NVARCHAR(200)  NOT NULL,
        Subject    NVARCHAR(300)  NULL,
        Purpose    VARCHAR(30)    NOT NULL,       -- Test / ForgotPassword / ...
        IsSent     BIT            NOT NULL,
        Response   NVARCHAR(1000) NULL,
        DurationMs INT            NULL,
        AddedDate  DATETIME       NOT NULL CONSTRAINT DF_EmailLog_Added DEFAULT (GETDATE())
    );
    CREATE INDEX IX_EmailLog_Added ON dbo.EmailLog (AddedDate DESC);
END
GO
