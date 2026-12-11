using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    public class TransactionRepository : ITransactionRepository
    {
        private readonly string _connectionString;

        public TransactionRepository()
        {
            _connectionString = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        public DashboardStats GetDashboardStats(int userId, bool allUsers = false)
        {
            const string sql = @"
                DECLARE @Today    DATETIME = CAST(CAST(GETDATE() AS DATE) AS DATETIME);
                DECLARE @Tomorrow DATETIME = DATEADD(DAY, 1, @Today);

                SELECT
                    -- Closing balance = live UserBal from User table
                    ISNULL((SELECT TOP 1 UserBal
                            FROM [User] WHERE Id = @UserId), 0)
                        AS ClosingBalance,

                    -- Opening balance = OP_Bal of first TxnLedger entry today;
                    --   if no entry today, use CL_Bal of last entry before today;
                    --   if no TxnLedger at all, fall back to current UserBal
                    ISNULL(
                        (SELECT TOP 1 OP_Bal FROM TxnLedger
                         WHERE UserId = @UserId AND TxnDate >= @Today ORDER BY Id ASC),
                        ISNULL(
                            (SELECT TOP 1 CL_Bal FROM TxnLedger
                             WHERE UserId = @UserId AND TxnDate < @Today ORDER BY Id DESC),
                            ISNULL((SELECT TOP 1 UserBal FROM [User] WHERE Id = @UserId), 0)
                        )
                    ) AS OpeningBalance,

                    -- Success amount today
                    ISNULL((SELECT SUM(Amount) FROM Recharge
                            WHERE (@All = 1 OR UserId = @UserId) AND StatusId = 1
                              AND RequestTime >= @Today AND RequestTime < @Tomorrow), 0)
                        AS SuccessAmount,

                    -- Failed amount today
                    ISNULL((SELECT SUM(Amount) FROM Recharge
                            WHERE (@All = 1 OR UserId = @UserId) AND StatusId in (2,4)
                              AND RequestTime >= @Today AND RequestTime < @Tomorrow), 0)
                        AS FailedAmount,

                    -- Refund (no dedicated table yet)
                    0.0 AS RefundAmount,

                    -- Credit balance: today's CR_Amt from TxnLedger
                    ISNULL((SELECT SUM(CR_Amt) FROM TxnLedger
                            WHERE UserId = @UserId
                              AND TxnDate >= @Today AND TxnDate < @Tomorrow), 0)
                        AS CreditBalance,

                    -- Today's earning: commission on success recharges
                    ISNULL((SELECT SUM(Recharge_Commision) FROM Recharge
                            WHERE (@All = 1 OR UserId = @UserId) AND StatusId = 1
                              AND RequestTime >= @Today AND RequestTime < @Tomorrow), 0)
                        AS TodayEarning,

                    -- Counts
                    ISNULL((SELECT COUNT(*) FROM Recharge
                            WHERE (@All = 1 OR UserId = @UserId)
                              AND RequestTime >= @Today AND RequestTime < @Tomorrow), 0)
                        AS TotalTxnCount,

                    ISNULL((SELECT COUNT(*) FROM Recharge
                            WHERE (@All = 1 OR UserId = @UserId) AND StatusId = 1
                              AND RequestTime >= @Today AND RequestTime < @Tomorrow), 0)
                        AS SuccessCount,

                    ISNULL((SELECT COUNT(*) FROM Recharge
                            WHERE (@All = 1 OR UserId = @UserId) AND StatusId in (2,4)
                              AND RequestTime >= @Today AND RequestTime < @Tomorrow), 0)
                        AS FailedCount,

                    ISNULL((SELECT COUNT(*) FROM Recharge
                            WHERE (@All = 1 OR UserId = @UserId) AND StatusId in (3,5)
                              AND RequestTime >= @Today AND RequestTime < @Tomorrow), 0)
                        AS PendingCount";

            using (var conn = new SqlConnection(_connectionString))
                return conn.QueryFirstOrDefault<DashboardStats>(sql, new { UserId = userId, All = allUsers ? 1 : 0 })
                       ?? new DashboardStats();
        }

        public List<RechargeHistoryItem> GetRecentRecharges(int? userId, int top = 10)
        {
            const string sql = @"
                SELECT TOP (@Top)
                    r.UserTxnId   AS TxnId,
                    r.OurRefTxnId,
                    r.ApiTxnId,
                    r.CustomerNo  AS Number,
                    ISNULL(o.Name, '-') AS Operator,
                    r.Amount,
                    ISNULL(r.Recharge_Commision, 0) AS Commission,
                    CASE r.StatusId
                        WHEN 1 THEN 'Success'
                        WHEN 2 THEN 'Failed'
                        WHEN 3 THEN 'Pending'
                        ELSE 'Hold'
                    END AS Status,
                    r.StatusMsg,
                    r.RequestTime AS Date
                FROM Recharge r
                LEFT JOIN [Operator] o ON o.Id = r.OpId
                WHERE (@UserId IS NULL OR r.UserId = @UserId)
                ORDER BY r.RequestTime DESC";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<RechargeHistoryItem>(sql, new { Top = top, UserId = userId }).ToList();
        }

        public List<RechargeHistoryItem> GetRechargeHistory(
            int? userId, DateTime fromDate, DateTime toDate, string status, string searchText,
            int? opId = null, int? circleId = null, int? vendorId = null,
            decimal? minAmount = null, decimal? maxAmount = null)
        {
            const string sql = @"
                SELECT
                    ROW_NUMBER() OVER (ORDER BY r.RequestTime DESC) AS SrNo,
                    r.Id     AS RecId,
                    r.StatusId,
                    CAST(CASE WHEN EXISTS (SELECT 1 FROM Complaint cp WHERE cp.RecId = r.Id)
                              THEN 1 ELSE 0 END AS BIT) AS HasComplaint,
                    r.TxnId  AS TxnId,
                    r.UserTxnId,
                    r.OurRefTxnId,
                    r.ApiTxnId,
                    r.OptTxnId,
                    r.CustomerNo AS Number,
                    ISNULL(o.Name, '-') AS Operator,
                    c.CircleName,
                    ISNULL(a.ApiName, '-') AS VendorName,
                    r.Amount,
                    ISNULL(r.Recharge_Commision, 0) AS Commission,
                    CASE r.StatusId WHEN 1 THEN 'Success' WHEN 2 THEN 'Failed' WHEN 3 THEN 'Pending' ELSE 'Hold' END AS Status,
                    r.StatusMsg,
                    CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id) AS UserName,
                    COALESCE(NULLIF(up.MobileNumber, ''),
                             CASE WHEN u.Username NOT LIKE '%[^0-9]%' THEN u.Username END) AS UserMobile,
                    r.RequestTime AS Date
                FROM Recharge r
                LEFT JOIN [Operator] o ON o.Id = r.OpId
                LEFT JOIN Circle c     ON c.Id = r.CircleId
                LEFT JOIN ApiSource a  ON a.Id = r.ApiId
                LEFT JOIN [User] u     ON u.Id = r.UserId
                OUTER APPLY (SELECT TOP 1 FullName, ORGName, MobileNumber FROM UserProfile WHERE UserId = r.UserId) up
                WHERE r.RequestTime >= @FromDate
                  AND r.RequestTime <  DATEADD(DAY, 1, @ToDate)
                  AND (@UserId   IS NULL OR r.UserId   = @UserId)
                  AND (@OpId     IS NULL OR r.OpId     = @OpId)
                  AND (@CircleId IS NULL OR r.CircleId = @CircleId)
                  AND (@VendorId IS NULL OR r.ApiId    = @VendorId)
                  AND (@MinAmt IS NULL OR r.Amount >= @MinAmt)
                  AND (@MaxAmt IS NULL OR r.Amount <= @MaxAmt)
                  AND (@Status IS NULL OR
                       -- Failed -> Success: now Success, but it was refunded as failed once, or an admin moved it from Failed
                       (@Status = 'FailedToSuccess' AND r.StatusId = 1 AND (
                            EXISTS (SELECT 1 FROM TxnLedger tl WITH (NOLOCK) WHERE tl.RecId = r.Id AND ISNULL(tl.CR_Amt, 0) > 0 AND tl.Remark LIKE '%Refund%')
                         OR EXISTS (SELECT 1 FROM RequestResponse m WITH (NOLOCK) WHERE m.RecId = r.Id AND m.Remark = 'Manual' AND m.RequestTxt LIKE 'Fail%-> Success%'))) OR
                       CASE r.StatusId WHEN 1 THEN 'Success' WHEN 2 THEN 'Failed' WHEN 3 THEN 'Pending' ELSE 'Hold' END = @Status)
                  AND (@Search IS NULL OR
                       r.UserTxnId   LIKE '%' + @Search + '%' OR
                       r.OurRefTxnId LIKE '%' + @Search + '%' OR
                       r.ApiTxnId    LIKE '%' + @Search + '%' OR
                       r.OptTxnId    LIKE '%' + @Search + '%' OR
                       r.CustomerNo  LIKE '%' + @Search + '%' OR
                       o.Name        LIKE '%' + @Search + '%' OR
                       u.Username    LIKE '%' + @Search + '%' OR
                       up.FullName   LIKE '%' + @Search + '%' OR
                       up.ORGName    LIKE '%' + @Search + '%' OR
                       up.MobileNumber LIKE '%' + @Search + '%')
                ORDER BY r.RequestTime DESC";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<RechargeHistoryItem>(sql, new
                {
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    UserId   = userId,
                    OpId     = opId     > 0 ? opId     : null,
                    CircleId = circleId > 0 ? circleId : null,
                    VendorId = vendorId > 0 ? vendorId : null,
                    Status   = string.IsNullOrWhiteSpace(status) ? (string)null : status,
                    Search   = string.IsNullOrWhiteSpace(searchText) ? (string)null : searchText.Trim(),
                    MinAmt   = minAmount > 0 ? minAmount : null,
                    MaxAmt   = maxAmount > 0 ? maxAmount : null
                }).ToList();
        }

        public List<LookupItem> GetOperatorLookup()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<LookupItem>("SELECT Id, Name FROM [Operator] ORDER BY Name").ToList();
        }

        public List<LookupItem> GetCircleLookup()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<LookupItem>("SELECT Id, CircleName AS Name FROM Circle ORDER BY CircleName").ToList();
        }

        public List<RequestResponseLogItem> GetRequestResponseLogs(long recId)
        {
            const string sql = @"
                SELECT
                    rr.Id,
                    ISNULL(t.TypeName, '-') AS UrlType,
                    ISNULL(a.ApiName, '-')  AS VendorName,
                    rr.RefId,
                    rr.Remark,
                    rr.RequestTxt,
                    rr.ResponseText,
                    rr.AddedDate
                FROM RequestResponse rr
                LEFT JOIN ApiUrl     u ON u.Id = rr.UrlId
                LEFT JOIN ApiUrlType t ON t.Id = u.UrlTypeId
                LEFT JOIN ApiSource  a ON a.Id = u.ApiId
                WHERE rr.RecId = @RecId
                ORDER BY rr.AddedDate, rr.Id";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<RequestResponseLogItem>(sql, new { RecId = recId }).ToList();
        }

        public List<RequestResponseReportItem> GetRequestResponseReport(DateTime fromDate, DateTime toDate,
            int? vendorId, int? urlTypeId, string searchText, int maxRows, int? userId = null)
        {
            // Search matches ids/numbers exactly-ish and the raw request/response text by substring.
            const string sql = @"
                SELECT TOP (@MaxRows)
                    rr.Id,
                    rr.RecId,
                    CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), us.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', us.Id) AS UserName,
                    rr.CustomerNo,
                    rr.UserTxnId,
                    ISNULL(t.TypeName, '-') AS UrlType,
                    ISNULL(a.ApiName, '-')  AS VendorName,
                    rr.RefId,
                    rr.Remark,
                    rr.RequestTxt,
                    rr.ResponseText,
                    rr.AddedDate
                FROM RequestResponse rr
                LEFT JOIN ApiUrl     u  ON u.Id  = rr.UrlId
                LEFT JOIN ApiUrlType t  ON t.Id  = u.UrlTypeId
                LEFT JOIN ApiSource  a  ON a.Id  = u.ApiId
                LEFT JOIN [User]     us ON us.Id = rr.UserId
                OUTER APPLY (SELECT TOP 1 FullName, ORGName FROM UserProfile WHERE UserId = rr.UserId) up
                WHERE rr.AddedDate >= @FromDate
                  AND rr.AddedDate <  DATEADD(DAY, 1, @ToDate)
                  AND (@VendorId  IS NULL OR u.ApiId     = @VendorId)
                  AND (@UrlTypeId IS NULL OR u.UrlTypeId = @UrlTypeId)
                  AND (@UserId    IS NULL OR rr.UserId   = @UserId)
                  AND (@Search IS NULL OR
                       CAST(rr.RecId AS VARCHAR(30)) = @Search OR
                       rr.RefId        LIKE '%' + @Search + '%' OR
                       rr.UserTxnId    LIKE '%' + @Search + '%' OR
                       rr.CustomerNo   LIKE '%' + @Search + '%' OR
                       us.Username     LIKE '%' + @Search + '%' OR up.FullName LIKE '%' + @Search + '%' OR up.ORGName LIKE '%' + @Search + '%' OR
                       rr.RequestTxt   LIKE '%' + @Search + '%' OR
                       rr.ResponseText LIKE '%' + @Search + '%')
                ORDER BY rr.AddedDate DESC, rr.Id DESC";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<RequestResponseReportItem>(sql, new
                {
                    MaxRows   = maxRows,
                    FromDate  = fromDate.Date,
                    ToDate    = toDate.Date,
                    VendorId  = vendorId,
                    UserId    = userId,
                    UrlTypeId = urlTypeId,
                    Search    = string.IsNullOrWhiteSpace(searchText) ? (string)null : searchText.Trim()
                }, commandTimeout: 120).ToList();
        }

        // Recharge owner shown as "Name - Company - Id" (same as the other reports)
        private const string UserNameSql =
            "CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), us.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', us.Id)";

        public List<CallbackReportItem> GetCallbackReport(DateTime fromDate, DateTime toDate, int? vendorId,
            string result, int? statusId, string searchText, int maxRows, int? userId = null)
        {
            // Callback rows may have no UrlId (unknown vendor) → fall back to the recharge's vendor.
            string sql = @"
                SELECT TOP (@MaxRows)
                    rr.Id, rr.RecId, rr.AddedDate, rr.Remark, rr.RefId,
                    " + UserNameSql + @" AS UserName,
                    COALESCE(rr.CustomerNo, r.CustomerNo) AS CustomerNo,
                    COALESCE(rr.UserTxnId, r.UserTxnId)   AS UserTxnId,
                    ISNULL(a.ApiName, '-') AS VendorName,
                    o.Name   AS Operator,
                    r.Amount,
                    r.StatusId,
                    rr.RequestTxt   AS RawText,
                    rr.ResponseText AS DecisionLog
                FROM RequestResponse rr WITH (NOLOCK)
                LEFT JOIN ApiUrl     u  ON u.Id  = rr.UrlId
                LEFT JOIN Recharge   r  ON r.Id  = rr.RecId
                LEFT JOIN ApiSource  a  ON a.Id  = COALESCE(u.ApiId, r.ApiId)
                LEFT JOIN [Operator] o  ON o.Id  = r.OpId
                LEFT JOIN [User]     us ON us.Id = COALESCE(rr.UserId, r.UserId)
                OUTER APPLY (SELECT TOP 1 FullName, ORGName FROM UserProfile WHERE UserId = us.Id) up
                WHERE rr.Remark IN ('CallBack', 'CallBack-Ignored')
                  AND rr.AddedDate >= @FromDate
                  AND rr.AddedDate <  DATEADD(DAY, 1, @ToDate)
                  AND (@VendorId IS NULL OR COALESCE(u.ApiId, r.ApiId) = @VendorId)
                  AND (@UserId   IS NULL OR COALESCE(rr.UserId, r.UserId) = @UserId)
                  AND (@Remark   IS NULL OR rr.Remark = @Remark)
                  AND (@StatusId IS NULL OR r.StatusId = @StatusId OR (@StatusId = 2 AND r.StatusId = 4))
                  AND (@Search IS NULL OR
                       CAST(rr.RecId AS VARCHAR(30)) = @Search OR
                       rr.RefId        LIKE '%' + @Search + '%' OR
                       rr.UserTxnId    LIKE '%' + @Search + '%' OR
                       rr.CustomerNo   LIKE '%' + @Search + '%' OR
                       r.ApiTxnId      LIKE '%' + @Search + '%' OR
                       r.OptTxnId      LIKE '%' + @Search + '%' OR
                       rr.RequestTxt   LIKE '%' + @Search + '%')
                ORDER BY rr.AddedDate DESC, rr.Id DESC";

            string remark = string.Equals(result, "applied", StringComparison.OrdinalIgnoreCase) ? "CallBack"
                          : string.Equals(result, "ignored", StringComparison.OrdinalIgnoreCase) ? "CallBack-Ignored"
                          : null;

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<CallbackReportItem>(sql, new
                {
                    MaxRows  = maxRows,
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    VendorId = vendorId,
                    UserId   = userId,
                    Remark   = remark,
                    StatusId = statusId,
                    Search   = string.IsNullOrWhiteSpace(searchText) ? (string)null : searchText.Trim()
                }, commandTimeout: 120).ToList();
        }

        public List<ManualStatusReportItem> GetManualStatusReport(DateTime fromDate, DateTime toDate, int? vendorId,
            int? statusId, string searchText, int? userId = null)
        {
            // New changes are logged in RequestResponse (Remark 'Manual': RefId = who, RequestTxt = "Old -> New",
            // ResponseText = message). Older ones exist only as "Manual status change by X" / "(by X)" in StatusMsg.
            string sql = @"
                WITH M AS (
                    SELECT 'Log' AS Source, m.AddedDate AS ChangedAt, m.RecId,
                           m.RequestTxt AS Change, m.RefId AS ChangedBy, m.ResponseText AS Note
                    FROM RequestResponse m WITH (NOLOCK)
                    WHERE m.Remark = 'Manual'
                      AND m.AddedDate >= @FromDate AND m.AddedDate < DATEADD(DAY, 1, @ToDate)
                    UNION ALL
                    SELECT 'Status msg', r.UpdatedDate, r.Id,
                           NULL, NULL, r.StatusMsg
                    FROM Recharge r WITH (NOLOCK)
                    WHERE (r.StatusMsg LIKE '%Manual status change by%' OR r.StatusMsg LIKE '%(by %)%')
                      AND r.UpdatedDate >= @FromDate AND r.UpdatedDate < DATEADD(DAY, 1, @ToDate)
                      AND NOT EXISTS (SELECT 1 FROM RequestResponse x WHERE x.RecId = r.Id AND x.Remark = 'Manual')
                )
                SELECT
                    M.Source, M.ChangedAt, M.RecId,
                    " + UserNameSql + @" AS UserName,
                    r.CustomerNo,
                    o.Name AS Operator,
                    ISNULL(a.ApiName, '-') AS VendorName,
                    r.Amount, r.StatusId,
                    M.Change, M.ChangedBy, M.Note
                FROM M
                INNER JOIN Recharge  r  WITH (NOLOCK) ON r.Id = M.RecId
                LEFT JOIN ApiSource  a  ON a.Id  = r.ApiId
                LEFT JOIN [Operator] o  ON o.Id  = r.OpId
                LEFT JOIN [User]     us ON us.Id = r.UserId
                OUTER APPLY (SELECT TOP 1 FullName, ORGName FROM UserProfile WHERE UserId = r.UserId) up
                WHERE (@VendorId IS NULL OR r.ApiId  = @VendorId)
                  AND (@UserId   IS NULL OR r.UserId = @UserId)
                  AND (@StatusId IS NULL OR r.StatusId = @StatusId OR (@StatusId = 2 AND r.StatusId = 4))
                  AND (@Search IS NULL OR
                       CAST(r.Id AS VARCHAR(30)) = @Search OR
                       r.CustomerNo LIKE '%' + @Search + '%' OR
                       r.UserTxnId  LIKE '%' + @Search + '%' OR
                       M.ChangedBy  LIKE '%' + @Search + '%' OR
                       M.Note       LIKE '%' + @Search + '%')
                ORDER BY M.ChangedAt DESC, M.RecId DESC";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<ManualStatusReportItem>(sql, new
                {
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    VendorId = vendorId,
                    UserId   = userId,
                    StatusId = statusId,
                    Search   = string.IsNullOrWhiteSpace(searchText) ? (string)null : searchText.Trim()
                }, commandTimeout: 120).ToList();
        }

        public List<RechargeHistoryItem> GetProcessingRecharges(int? vendorId, string searchText, int? userId = null)
        {
            const string sql = @"
                SELECT
                    ROW_NUMBER() OVER (ORDER BY r.RequestTime) AS SrNo,
                    r.Id     AS RecId,
                    r.StatusId,
                    r.UserTxnId AS TxnId,
                    r.OurRefTxnId,
                    r.ApiTxnId,
                    r.CustomerNo AS Number,
                    ISNULL(o.Name, '-') AS Operator,
                    ISNULL(a.ApiName, '-') AS VendorName,
                    r.Amount,
                    ISNULL(r.Recharge_Commision, 0) AS Commission,
                    'Pending' AS Status,
                    r.StatusMsg,
                    CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), us.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', us.Id) AS UserName,
                    COALESCE(NULLIF(up.MobileNumber, ''),
                             CASE WHEN us.Username NOT LIKE '%[^0-9]%' THEN us.Username END) AS UserMobile,
                    r.RequestTime AS Date
                FROM Recharge r
                LEFT JOIN [Operator] o  ON o.Id  = r.OpId
                LEFT JOIN ApiSource  a  ON a.Id  = r.ApiId
                LEFT JOIN [User]     us ON us.Id = r.UserId
                OUTER APPLY (SELECT TOP 1 FullName, ORGName, MobileNumber FROM UserProfile WHERE UserId = r.UserId) up
                WHERE r.StatusId = 3
                  AND (@VendorId IS NULL OR r.ApiId = @VendorId)
                  AND (@UserId   IS NULL OR r.UserId = @UserId)
                  AND (@Search IS NULL OR
                       CAST(r.Id AS VARCHAR(30)) = @Search OR
                       r.UserTxnId   LIKE '%' + @Search + '%' OR
                       r.OurRefTxnId LIKE '%' + @Search + '%' OR
                       r.ApiTxnId    LIKE '%' + @Search + '%' OR
                       r.CustomerNo  LIKE '%' + @Search + '%' OR
                       us.Username   LIKE '%' + @Search + '%' OR up.FullName LIKE '%' + @Search + '%' OR up.ORGName LIKE '%' + @Search + '%')
                ORDER BY r.RequestTime";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<RechargeHistoryItem>(sql, new
                {
                    VendorId = vendorId,
                    UserId   = userId,
                    Search   = string.IsNullOrWhiteSpace(searchText) ? (string)null : searchText.Trim()
                }).ToList();
        }

        public List<LookupItem> GetVendorLookup()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<LookupItem>("SELECT Id, ApiName AS Name FROM ApiSource ORDER BY ApiName").ToList();
        }

        public List<LookupItem> GetUrlTypeLookup()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<LookupItem>("SELECT Id, TypeName AS Name FROM ApiUrlType ORDER BY Id").ToList();
        }

        public List<TransactionHistoryItem> GetTransactionHistory(
            int? userId, DateTime fromDate, DateTime toDate, string type, string searchText)
        {
            const string sql = @"
                SELECT
                    ROW_NUMBER() OVER (ORDER BY t.TxnDate DESC) AS SrNo,
                    t.RefTxnId   AS TxnId,
                    ISNULL(tt.TypeName, 'Unknown') AS Type,
                    ISNULL(t.Remark, '-') AS Description,
                    t.CR_Amt AS Credit,
                    t.DB_Amt AS Debit,
                    t.CL_Bal AS Balance,                    CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id) AS UserName,
                    COALESCE(NULLIF(up.MobileNumber, ''),
                             CASE WHEN u.Username NOT LIKE '%[^0-9]%' THEN u.Username END) AS UserMobile,                    t.TxnDate AS Date
                FROM TxnLedger t
                LEFT JOIN TxnType tt ON tt.Id = t.TxnTypeId
                LEFT JOIN [User]  u  ON u.Id  = t.UserId
                OUTER APPLY (SELECT TOP 1 FullName, ORGName, MobileNumber FROM UserProfile WHERE UserId = t.UserId) up
                WHERE t.TxnDate >= @FromDate
                  AND t.TxnDate <  DATEADD(DAY, 1, @ToDate)
                  AND (@UserId IS NULL OR t.UserId = @UserId)
                  AND (@Type   IS NULL OR tt.TypeName = @Type)
                  AND (@Search IS NULL OR
                       t.RefTxnId LIKE '%' + @Search + '%' OR
                       t.Remark   LIKE '%' + @Search + '%' OR
                       u.Username LIKE '%' + @Search + '%' OR up.FullName LIKE '%' + @Search + '%' OR up.ORGName LIKE '%' + @Search + '%' OR
                       up.FullName LIKE '%' + @Search + '%' OR
                       up.MobileNumber LIKE '%' + @Search + '%')
                ORDER BY t.TxnDate DESC";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<TransactionHistoryItem>(sql, new
                {
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    UserId   = userId,
                    Type     = string.IsNullOrWhiteSpace(type) ? (string)null : type,
                    Search   = string.IsNullOrWhiteSpace(searchText) ? (string)null : searchText.Trim()
                }).ToList();
        }

        public List<OutStandingItem> GetOutStandingReport(
            int? userId, DateTime fromDate, DateTime toDate, int? txnTypeId, int? amtTypeId, string searchText)
        {
            const string sql = @"
                SELECT
                    t.Id,
                    CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id) AS UserName,
                    t.RefTxnId,
                    ISNULL(t.OP_Bal, 0) AS OpeningBal,
                    ISNULL(t.CR_Amt, 0) AS Credit,
                    ISNULL(t.DB_Amt, 0) AS Debit,
                    ISNULL(t.CL_Bal, 0) AS ClosingBal,
                    at.AmtTypeName AS AmtType,
                    tt.TypeName    AS TxnType,
                    t.TxnDate,
                    t.Remark
                FROM TxnLedgerCredit t
                LEFT JOIN [User]  u  ON u.Id  = t.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName, p.MobileNumber FROM UserProfile p WHERE p.UserId = t.UserId) up
                LEFT JOIN AmtType at ON at.Id = t.AmtTypeId
                LEFT JOIN TxnType tt ON tt.Id = t.TxnTypeId
                WHERE t.TxnDate >= @FromDate
                  AND t.TxnDate <  DATEADD(DAY, 1, @ToDate)
                  AND (@UserId    IS NULL OR t.UserId    = @UserId)
                  AND (@TxnTypeId IS NULL OR t.TxnTypeId = @TxnTypeId)
                  AND (@AmtTypeId IS NULL OR t.AmtTypeId = @AmtTypeId)
                  AND (@Search IS NULL OR
                       t.RefTxnId LIKE '%' + @Search + '%' OR
                       t.Remark   LIKE '%' + @Search + '%' OR
                       u.Username LIKE '%' + @Search + '%' OR up.FullName LIKE '%' + @Search + '%' OR up.ORGName LIKE '%' + @Search + '%' OR
                       up.FullName LIKE '%' + @Search + '%' OR
                       up.MobileNumber LIKE '%' + @Search + '%')
                ORDER BY t.TxnDate DESC, t.Id DESC";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<OutStandingItem>(sql, new
                {
                    FromDate  = fromDate.Date,
                    ToDate    = toDate.Date,
                    UserId    = userId,
                    TxnTypeId = txnTypeId,
                    AmtTypeId = amtTypeId,
                    Search    = string.IsNullOrWhiteSpace(searchText) ? (string)null : searchText.Trim()
                }).ToList();
        }

        public decimal? GetOutStandingBalance(int userId)
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.ExecuteScalar<decimal?>(
                    "SELECT UserOutStandingBal FROM [User] WHERE Id = @Id", new { Id = userId });
        }

        public List<LookupItem> GetTxnTypes()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<LookupItem>("SELECT Id, TypeName AS Name FROM TxnType ORDER BY Id").ToList();
        }

        public List<LookupItem> GetAmtTypes()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<LookupItem>("SELECT Id, AmtTypeName AS Name FROM AmtType ORDER BY Id").ToList();
        }
    }
}
