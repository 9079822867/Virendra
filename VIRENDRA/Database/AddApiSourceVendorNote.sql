-- Adds a free-text note for each vendor (API source), shown in the Remark column of the vendor list.
-- ApiSource.Remark is NOT a note: it holds the vendor's API key / token ({{api_key}}).
-- Safe to run more than once.
IF COL_LENGTH('dbo.ApiSource', 'VendorNote') IS NULL
BEGIN
    ALTER TABLE dbo.ApiSource ADD VendorNote NVARCHAR(500) NULL;
END
GO
