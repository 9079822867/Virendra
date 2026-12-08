-- Vendor callback IP whitelist (Vendor > Edit > "Callback allowed IPs").
-- Empty / NULL = any IP may call back, but then a vendor can no longer turn a Success into
-- Failed (that would refund the user); only Pending -> Success/Failed is accepted.
IF COL_LENGTH('dbo.ApiSource', 'CallbackIPs') IS NULL
    ALTER TABLE dbo.ApiSource ADD CallbackIPs VARCHAR(500) NULL;
GO
