-- Mobile app sessions: one row per device login, so one user id can be signed in on
-- several devices at once. Used by MobileAppController (Login / Logout / LogoutAll /
-- DeviceList) through MobileAppRepository. Until this table exists the app falls back to
-- the old single token in User.AppToken (one device at a time).

IF OBJECT_ID('dbo.UserAppSession') IS NULL
BEGIN
    CREATE TABLE [dbo].[UserAppSession](
        [Id]           [bigint] IDENTITY(1,1) NOT NULL,
        [UserId]       [int]          NOT NULL,
        [Token]        [varchar](64)  NOT NULL,
        [DeviceId]     [varchar](100) NULL,   -- IMEI / device id sent by the app
        [DeviceName]   [varchar](100) NULL,   -- e.g. "Redmi Note 12"
        [FireToken]    [varchar](500) NULL,   -- Firebase push token of this device
        [IPAddress]    [varchar](50)  NULL,
        [AppVersion]   [varchar](20)  NULL,
        [LoginDate]    [datetime2](7) NOT NULL CONSTRAINT [DF_UserAppSession_LoginDate] DEFAULT (GETDATE()),
        [LastSeenDate] [datetime2](7) NULL,
        [IsActive]     [bit]          NOT NULL CONSTRAINT [DF_UserAppSession_IsActive] DEFAULT (1),
        [LogoutDate]   [datetime2](7) NULL,
        CONSTRAINT [PK_UserAppSession] PRIMARY KEY CLUSTERED ([Id] ASC)
    ) ON [PRIMARY];

    CREATE UNIQUE NONCLUSTERED INDEX [UX_UserAppSession_Token]
        ON [dbo].[UserAppSession] ([Token]);

    CREATE NONCLUSTERED INDEX [IX_UserAppSession_UserId]
        ON [dbo].[UserAppSession] ([UserId], [IsActive]) INCLUDE ([DeviceId], [LoginDate]);
END
GO
