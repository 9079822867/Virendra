-- Application exception log (Setup > Exception Log).
-- Same error (same Hash) while still open is counted on one row (Occurrences / LastSeen)
-- instead of a new row each time.
IF OBJECT_ID('dbo.ExceptionLog', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ExceptionLog
    (
        Id            BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ExceptionLog PRIMARY KEY,
        Hash          CHAR(40)        NOT NULL,            -- SHA1 of type + message + top frames
        Source        VARCHAR(20)     NOT NULL,            -- Web / Api / App / Code
        ExceptionType NVARCHAR(300)   NOT NULL,
        Message       NVARCHAR(2000)  NULL,
        StackTrace    NVARCHAR(MAX)   NULL,
        Context       NVARCHAR(300)   NULL,                -- where in our code it was caught
        Url           NVARCHAR(1000)  NULL,                -- secrets (token, key, password…) masked
        HttpMethod    VARCHAR(10)     NULL,
        UserId        INT             NULL,
        Username      NVARCHAR(100)   NULL,
        IpAddress     VARCHAR(64)     NULL,
        UserAgent     NVARCHAR(500)   NULL,
        Occurrences   INT             NOT NULL CONSTRAINT DF_ExceptionLog_Occ   DEFAULT (1),
        FirstSeen     DATETIME        NOT NULL CONSTRAINT DF_ExceptionLog_First DEFAULT (GETDATE()),
        LastSeen      DATETIME        NOT NULL CONSTRAINT DF_ExceptionLog_Last  DEFAULT (GETDATE()),
        IsResolved    BIT             NOT NULL CONSTRAINT DF_ExceptionLog_Res   DEFAULT (0),
        ResolvedById  INT             NULL,
        ResolvedDate  DATETIME        NULL
    );

    CREATE INDEX IX_ExceptionLog_Open     ON dbo.ExceptionLog (Hash) WHERE IsResolved = 0;
    CREATE INDEX IX_ExceptionLog_LastSeen ON dbo.ExceptionLog (LastSeen DESC);
END
GO
