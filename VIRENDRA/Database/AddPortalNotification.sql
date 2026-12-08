/*
    Portal notifications (managed by admin on Setup > Notifications) and who has read them.
    Safe to run more than once.

    PortalNotification
      TargetRoleId  NULL = every role, else only that RoleId
      TargetUserId  NULL = everyone (within the role), else only that user
      IsPopup       1 = also shown as a pop-up after login until the user closes it
      IsMarquee     1 = also scrolls in the ticker bar on top of every portal page while live
      StartDate / EndDate  NULL = no limit; shown only while GETDATE() is inside the window
*/
IF OBJECT_ID('dbo.PortalNotification', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.PortalNotification
    (
        Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PortalNotification PRIMARY KEY,
        Title        NVARCHAR(150)  NOT NULL,
        Message      NVARCHAR(2000) NOT NULL,
        NotifyType   VARCHAR(20)    NOT NULL CONSTRAINT DF_PortalNotification_Type DEFAULT ('info'),
        TargetRoleId TINYINT        NULL,
        TargetUserId INT            NULL,
        IsPopup      BIT            NOT NULL CONSTRAINT DF_PortalNotification_Popup  DEFAULT (0),
        IsMarquee    BIT            NOT NULL CONSTRAINT DF_PortalNotification_Marquee DEFAULT (0),
        IsActive     BIT            NOT NULL CONSTRAINT DF_PortalNotification_Active DEFAULT (1),
        StartDate    DATETIME2      NULL,
        EndDate      DATETIME2      NULL,
        AddedDate    DATETIME2      NOT NULL CONSTRAINT DF_PortalNotification_Added DEFAULT (GETDATE()),
        AddedById    INT            NULL,
        UpdatedDate  DATETIME2      NULL,
        UpdatedById  INT            NULL
    );
    CREATE INDEX IX_PortalNotification_Active ON dbo.PortalNotification (IsActive, StartDate, EndDate);
END
GO

-- Added later: databases that already have the table get the column here
IF COL_LENGTH('dbo.PortalNotification', 'IsMarquee') IS NULL
    ALTER TABLE dbo.PortalNotification
        ADD IsMarquee BIT NOT NULL CONSTRAINT DF_PortalNotification_Marquee DEFAULT (0);
GO

IF OBJECT_ID('dbo.PortalNotificationRead', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.PortalNotificationRead
    (
        NotificationId INT       NOT NULL,
        UserId         INT       NOT NULL,
        ReadDate       DATETIME2 NOT NULL CONSTRAINT DF_PortalNotificationRead_Date DEFAULT (GETDATE()),
        CONSTRAINT PK_PortalNotificationRead PRIMARY KEY (NotificationId, UserId),
        CONSTRAINT FK_PortalNotificationRead_Notification FOREIGN KEY (NotificationId)
            REFERENCES dbo.PortalNotification (Id) ON DELETE CASCADE
    );
END
GO
