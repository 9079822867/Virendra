-- Public website contact form (SiteController.Contact), listed for admins under
-- Manage -> Enquiries (EnquiryController).

IF OBJECT_ID('dbo.ContactEnquiry') IS NULL
BEGIN
    CREATE TABLE [dbo].[ContactEnquiry](
        [Id]          [bigint] IDENTITY(1,1) NOT NULL,
        [Name]        [nvarchar](100)  NOT NULL,
        [Mobile]      [varchar](15)    NOT NULL,
        [Email]       [varchar](100)   NULL,
        [Subject]     [varchar](50)    NOT NULL,
        [Message]     [nvarchar](2000) NOT NULL,
        [IPAddress]   [varchar](50)    NULL,
        [AddedDate]   [datetime2](7)   NOT NULL CONSTRAINT [DF_ContactEnquiry_AddedDate] DEFAULT (GETDATE()),
        [IsHandled]   [bit]            NOT NULL CONSTRAINT [DF_ContactEnquiry_IsHandled] DEFAULT (0),
        [HandledById] [int]            NULL,
        [HandledDate] [datetime2](7)   NULL,
        CONSTRAINT [PK_ContactEnquiry] PRIMARY KEY CLUSTERED ([Id] ASC)
    ) ON [PRIMARY];

    CREATE NONCLUSTERED INDEX [IX_ContactEnquiry_IP_Date]
        ON [dbo].[ContactEnquiry] ([IPAddress], [AddedDate]);
END
GO
