-- Built-in "default" vendors (ApiSource): 1 = Success, 2 = Process, 3 = Failed.
-- usp_RechargeCreate refuses a vendor that has no operator code (error 11) or no recharge URL
-- (error 14), so each default vendor needs both, like vendor 1 always had. RechargeService gives
-- the status itself for these vendors and never calls the URL (see DEFAULT_*_API there).
-- Already applied to VRECHARGEDB on 2026-12-08; safe to run again.

INSERT INTO OperatorCode (OpId, ApiId, OpCode, AddedDate, AddedById)
SELECT o.Id, v.ApiId, CONVERT(varchar(10), o.Id), GETDATE(), 4
FROM [Operator] o
CROSS JOIN (VALUES (2), (3)) v(ApiId)
WHERE NOT EXISTS (SELECT 1 FROM OperatorCode c WHERE c.ApiId = v.ApiId AND c.OpId = o.Id);
GO

INSERT INTO ApiUrl (ApiId, URL, UrlTypeId, Method, ResType, AddedDate, AddedById, IsActive)
SELECT v.ApiId, v.Url, 1, 'GET', 'JSON (application/json)', GETDATE(), 4, 1
FROM (VALUES (2, 'default-process'), (3, 'default-failed')) v(ApiId, Url)
WHERE NOT EXISTS (SELECT 1 FROM ApiUrl u WHERE u.ApiId = v.ApiId AND u.UrlTypeId = 1);
GO

-- Recharges left on Hold by the old route-error loop (#9): never debited, so fail them without a refund.
UPDATE r SET StatusId = 2, ResponseTime = GETDATE(), UpdatedDate = GETDATE(),
       StatusMsg = 'Failed: not sent - Process vendor was not set up (no debit, no refund)'
FROM Recharge r
WHERE r.StatusId = 5 AND r.ApiId = 2 AND r.StatusMsg LIKE 'EZ002C11%'
  AND NOT EXISTS (SELECT 1 FROM TxnLedger t WHERE t.RecId = r.Id);
GO
