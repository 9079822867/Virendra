-- SEO settings (Setup > SEO Settings).
-- SeoSetting: one row (Id = 1) for the whole public site.
-- SeoPage: optional overrides per public page; empty = the page's built-in title / description.
IF OBJECT_ID('dbo.SeoSetting', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SeoSetting
    (
        Id                 INT            NOT NULL CONSTRAINT PK_SeoSetting PRIMARY KEY CONSTRAINT CK_SeoSetting_One CHECK (Id = 1),
        SiteUrl            NVARCHAR(200)  NULL,      -- https://www.example.com (canonical links, sitemap)
        AllowIndexing      BIT            NOT NULL CONSTRAINT DF_SeoSetting_Index DEFAULT (1),
        DefaultImage       NVARCHAR(500)  NULL,      -- social share image (1200x630)
        DefaultKeywords    NVARCHAR(500)  NULL,
        GoogleVerification NVARCHAR(200)  NULL,      -- Search Console "google-site-verification" content
        BingVerification   NVARCHAR(200)  NULL,      -- "msvalidate.01" content
        GoogleAnalyticsId  VARCHAR(30)    NULL,      -- G-XXXXXXXXXX
        FacebookUrl        NVARCHAR(300)  NULL,
        InstagramUrl       NVARCHAR(300)  NULL,
        TwitterUrl         NVARCHAR(300)  NULL,
        LinkedInUrl        NVARCHAR(300)  NULL,
        YouTubeUrl         NVARCHAR(300)  NULL,
        UpdatedById        INT            NULL,
        UpdatedDate        DATETIME       NULL
    );
    INSERT INTO dbo.SeoSetting (Id) VALUES (1);
END
GO

IF OBJECT_ID('dbo.SeoPage', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SeoPage
    (
        PageKey      VARCHAR(30)    NOT NULL CONSTRAINT PK_SeoPage PRIMARY KEY,   -- Site action: Index, About …
        Title        NVARCHAR(150)  NULL,
        Description  NVARCHAR(320)  NULL,
        Keywords     NVARCHAR(500)  NULL,
        Image        NVARCHAR(500)  NULL,
        NoIndex      BIT            NOT NULL CONSTRAINT DF_SeoPage_NoIndex   DEFAULT (0),
        InSitemap    BIT            NOT NULL CONSTRAINT DF_SeoPage_InSitemap DEFAULT (1),
        ChangeFreq   VARCHAR(10)    NULL,
        Priority     DECIMAL(2,1)   NULL,
        UpdatedById  INT            NULL,
        UpdatedDate  DATETIME       NULL
    );
END
GO
