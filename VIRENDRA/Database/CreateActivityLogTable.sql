-- Activity log written by Infrastructure\ActivityLogAttribute (global MVC filter)
-- and read by the Activity Log report (ActivityLogController).

IF OBJECT_ID('dbo.ActivityLog') IS NULL
BEGIN
    CREATE TABLE [dbo].[ActivityLog](
        [Id] [bigint] IDENTITY(1,1) NOT NULL,
        [UserId] [int] NULL,
        [ActivityName] [varchar](200) NULL,
        [ActivityDate] [datetime2](7) NULL,
        [IPAddress] [varchar](50) NULL,
        [ActivityPage] [varchar](100) NULL,
        [Remark] [varchar](max) NULL,
     CONSTRAINT [PK_ActivityLog] PRIMARY KEY CLUSTERED ([Id] ASC)
    ) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO

-- Optional: speeds up the report's date-range filter once the table grows.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ActivityLog_ActivityDate' AND object_id = OBJECT_ID('dbo.ActivityLog'))
    CREATE NONCLUSTERED INDEX [IX_ActivityLog_ActivityDate]
        ON [dbo].[ActivityLog] ([ActivityDate] DESC)
        INCLUDE ([UserId], [ActivityName]);
GO
