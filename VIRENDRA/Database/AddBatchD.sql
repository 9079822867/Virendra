/* Batch D (client list of 13 points). Safe to run more than once.
   1. Support: several call / WhatsApp numbers, stored comma-separated.
   4. Notifications: banner option; popups show on every login.
   10. Block Route: message sent to the user when a recharge is blocked.
   12. Role & Permission: Edit is now offered on every module; saved rows of the former
       view-only modules get Edit = View so nothing that worked before is blocked. */

-- 1. SupportSetting numbers: VARCHAR(20) -> VARCHAR(250)
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.SupportSetting') AND name = 'Mobile' AND max_length < 250)
    ALTER TABLE dbo.SupportSetting ALTER COLUMN Mobile VARCHAR(250) NULL;
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.SupportSetting') AND name = 'WhatsApp' AND max_length < 250)
    ALTER TABLE dbo.SupportSetting ALTER COLUMN WhatsApp VARCHAR(250) NULL;
GO

-- 4. PortalNotification.IsBanner
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.PortalNotification') AND name = 'IsBanner')
    ALTER TABLE dbo.PortalNotification ADD IsBanner BIT NOT NULL CONSTRAINT DF_PortalNotification_IsBanner DEFAULT (0);
GO
-- Existing popups: show on every login (client point 4)
UPDATE dbo.PortalNotification SET ShowEveryLogin = 1 WHERE IsPopup = 1 AND ISNULL(ShowEveryLogin, 0) = 0;
GO

-- 10. BlockRoute.BlockMessage
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.BlockRoute') AND name = 'BlockMessage')
    ALTER TABLE dbo.BlockRoute ADD BlockMessage NVARCHAR(200) NULL;
GO

-- 12. Former view-only modules: keep what each role could do before
IF OBJECT_ID('dbo.RolePermission') IS NOT NULL
    UPDATE dbo.RolePermission
    SET CanEdit = CanView
    WHERE CanEdit = 0 AND CanView = 1
      AND ModuleKey IN ('user_outstanding', 'recharge_history', 'ledger', 'outstanding_report', 'gst_invoices',
                        'operator_summary', 'user_package_report', 'daybook', 'request_response',
                        'callback_report', 'manual_report', 'activity_log', 'my_commission', 'api_docs');
GO
