-- SMS gateway (Setup > SMS Settings) for OTP messages, and a log of every SMS sent.
-- One settings row (Id = 1). Url / PostBody / Headers are templates with placeholders:
--   {mobile} 10 digits, {mobile91} with 91 prefix, {otp}, {message}, {minutes},
--   {apikey}, {sender}, {template}
IF OBJECT_ID('dbo.SmsSetting', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SmsSetting
    (
        Id              INT            NOT NULL CONSTRAINT PK_SmsSetting PRIMARY KEY CONSTRAINT CK_SmsSetting_One CHECK (Id = 1),
        IsEnabled       BIT            NOT NULL CONSTRAINT DF_SmsSetting_Enabled DEFAULT (0),
        Provider        VARCHAR(30)    NULL,          -- MSG91 / Fast2SMS / 2Factor / Custom (preset used)
        HttpMethod      VARCHAR(10)    NOT NULL CONSTRAINT DF_SmsSetting_Method DEFAULT ('GET'),
        Url             NVARCHAR(1000) NULL,
        PostBody        NVARCHAR(2000) NULL,
        ContentType     VARCHAR(100)   NULL,
        Headers         NVARCHAR(1000) NULL,          -- one "Name: value" per line
        ApiKey          NVARCHAR(300)  NULL,
        SenderId        NVARCHAR(20)   NULL,
        TemplateId      NVARCHAR(100)  NULL,          -- DLT / provider template id
        OtpMessage      NVARCHAR(500)  NULL,
        SuccessText     NVARCHAR(200)  NULL,          -- response must contain this (empty = any 2xx)
        UpdatedById     INT            NULL,
        UpdatedDate     DATETIME       NULL
    );
    INSERT INTO dbo.SmsSetting (Id, OtpMessage)
    VALUES (1, N'{otp} is your OTP to reset your password. Valid for {minutes} minutes. Do not share it with anyone.');
END
GO

IF OBJECT_ID('dbo.SmsLog', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SmsLog
    (
        Id          BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SmsLog PRIMARY KEY,
        UserId      INT            NULL,
        Mobile      VARCHAR(15)    NOT NULL,
        Purpose     VARCHAR(30)    NOT NULL,          -- ForgotPassword / Test
        Provider    VARCHAR(30)    NULL,
        IsSent      BIT            NOT NULL,
        HttpStatus  INT            NULL,
        Response    NVARCHAR(1000) NULL,              -- OTP and API key masked
        DurationMs  INT            NULL,
        AddedDate   DATETIME       NOT NULL CONSTRAINT DF_SmsLog_Added DEFAULT (GETDATE())
    );
    CREATE INDEX IX_SmsLog_Added ON dbo.SmsLog (AddedDate DESC);
END
GO
