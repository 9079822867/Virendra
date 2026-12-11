using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>
    /// Transaction-wise ledger (client changes #12 and #13): one row per transaction instead of one per
    /// ledger entry. A recharge's debit, commission and any refund are rolled into one row with the
    /// balance before the first entry (Opening) and after the last one (Closing).
    /// Users read TxnLedger; vendors read ApiWalletTxn. Entries without a recharge (top-up, manual
    /// credit / debit) stay one row each, grouped by their reference.
    /// </summary>
    public class TxnWiseLedgerRepository
    {
        private readonly string _conn;

        public TxnWiseLedgerRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        // Commission rows: TxnType named "...Comm..." or a "Commission ..." remark (InsertCommissionLedger writes "Commission Credit - ...")
        private const string UserSql = @"
            WITH L AS (
                SELECT t.Id, t.RecId, t.RefTxnId, t.TxnDate, t.UserId AS PartyId,
                       ISNULL(t.OP_Bal, 0) AS OP_Bal, ISNULL(t.CR_Amt, 0) AS CR, ISNULL(t.DB_Amt, 0) AS DB,
                       ISNULL(t.CL_Bal, 0) AS CL_Bal, t.Remark,
                       CASE WHEN tt.TypeName LIKE '%Comm%' OR t.Remark LIKE '%Commission%' OR t.Remark LIKE '%Comm Credit%' THEN 1 ELSE 0 END AS IsComm,
                       COALESCE('R' + CAST(t.RecId AS VARCHAR(20)), 'T' + NULLIF(LTRIM(RTRIM(t.RefTxnId)), ''), 'I' + CAST(t.Id AS VARCHAR(20))) AS GKey
                FROM TxnLedger t WITH (NOLOCK)
                LEFT JOIN TxnType tt ON tt.Id = t.TxnTypeId
                WHERE t.TxnDate >= @FromDate AND t.TxnDate < DATEADD(DAY, 1, @ToDate)
                  AND (@PartyId IS NULL OR t.UserId = @PartyId)
            ),
            G AS (
                SELECT GKey, PartyId, MIN(Id) AS FirstId, MAX(Id) AS LastId, MAX(RecId) AS RecId,
                       SUM(DB) AS Debit,
                       SUM(CASE WHEN IsComm = 1 THEN CR ELSE 0 END) AS Commission,
                       SUM(CASE WHEN IsComm = 0 THEN CR ELSE 0 END) AS Credit,
                       COUNT(*) AS Entries
                FROM L GROUP BY GKey, PartyId
            )
            SELECT G.FirstId AS Id, f.TxnDate AS Date, G.RecId, f.RefTxnId, G.Entries,
                   {{USERNAME}} AS PartyName,
                   r.CustomerNo AS Number, o.Name AS Operator, r.Amount AS RechargeAmount,
                   CASE r.StatusId WHEN 1 THEN 'Success' WHEN 2 THEN 'Failed' WHEN 3 THEN 'Pending' WHEN 4 THEN 'Refund' WHEN 5 THEN 'Hold' END AS Status,
                   f.OP_Bal AS Opening, G.Debit, G.Commission, G.Credit, l.CL_Bal AS Closing,
                   f.Remark
            FROM G
            JOIN L f ON f.Id = G.FirstId
            JOIN L l ON l.Id = G.LastId
            LEFT JOIN Recharge   r WITH (NOLOCK) ON r.Id = G.RecId
            LEFT JOIN [Operator] o ON o.Id = r.OpId
            LEFT JOIN [User]     u ON u.Id = G.PartyId
            OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up
            WHERE (@Search IS NULL OR f.RefTxnId LIKE '%' + @Search + '%' OR f.Remark LIKE '%' + @Search + '%'
                   OR r.CustomerNo LIKE '%' + @Search + '%' OR CAST(G.RecId AS VARCHAR(20)) = @Search)
            ORDER BY G.FirstId DESC";

        // Vendor side: Ins_Amt is the vendor's incentive (commission); CR rows named commission count there too
        private const string VendorSql = @"
            WITH L AS (
                SELECT w.Id, w.RecId, CAST(w.RefTxnId AS VARCHAR(30)) AS RefTxnId, w.TxnDate, w.ApiId AS PartyId,
                       ISNULL(w.OP_Bal, 0) AS OP_Bal, ISNULL(w.CR_Amt, 0) AS CR, ISNULL(w.Ins_Amt, 0) AS Ins, ISNULL(w.DB_Amt, 0) AS DB,
                       ISNULL(w.CL_Bal, 0) AS CL_Bal, w.Remark,
                       CASE WHEN tt.TypeName LIKE '%Comm%' OR w.Remark LIKE '%Commission%' THEN 1 ELSE 0 END AS IsComm,
                       COALESCE('R' + CAST(w.RecId AS VARCHAR(20)), 'T' + CAST(w.RefTxnId AS VARCHAR(30)), 'I' + CAST(w.Id AS VARCHAR(20))) AS GKey
                FROM ApiWalletTxn w WITH (NOLOCK)
                LEFT JOIN TxnType tt ON tt.Id = w.TxnTypeId
                WHERE w.TxnDate >= @FromDate AND w.TxnDate < DATEADD(DAY, 1, @ToDate)
                  AND (@PartyId IS NULL OR w.ApiId = @PartyId)
            ),
            G AS (
                SELECT GKey, PartyId, MIN(Id) AS FirstId, MAX(Id) AS LastId, MAX(RecId) AS RecId,
                       SUM(DB) AS Debit,
                       SUM(Ins + CASE WHEN IsComm = 1 THEN CR ELSE 0 END) AS Commission,
                       SUM(CASE WHEN IsComm = 0 THEN CR ELSE 0 END) AS Credit,
                       COUNT(*) AS Entries
                FROM L GROUP BY GKey, PartyId
            )
            SELECT G.FirstId AS Id, f.TxnDate AS Date, G.RecId, f.RefTxnId, G.Entries,
                   ISNULL(a.ApiName, '-') AS PartyName,
                   r.CustomerNo AS Number, o.Name AS Operator, r.Amount AS RechargeAmount,
                   CASE r.StatusId WHEN 1 THEN 'Success' WHEN 2 THEN 'Failed' WHEN 3 THEN 'Pending' WHEN 4 THEN 'Refund' WHEN 5 THEN 'Hold' END AS Status,
                   f.OP_Bal AS Opening, G.Debit, G.Commission, G.Credit, l.CL_Bal AS Closing,
                   f.Remark
            FROM G
            JOIN L f ON f.Id = G.FirstId
            JOIN L l ON l.Id = G.LastId
            LEFT JOIN ApiSource  a ON a.Id = G.PartyId
            LEFT JOIN Recharge   r WITH (NOLOCK) ON r.Id = G.RecId
            LEFT JOIN [Operator] o ON o.Id = r.OpId
            WHERE (@Search IS NULL OR f.RefTxnId LIKE '%' + @Search + '%' OR f.Remark LIKE '%' + @Search + '%'
                   OR r.CustomerNo LIKE '%' + @Search + '%' OR CAST(G.RecId AS VARCHAR(20)) = @Search)
            ORDER BY G.FirstId DESC";

        public List<TxnWiseLedgerRow> GetUserLedger(int? userId, DateTime fromDate, DateTime toDate, string search) =>
            Run(UserSql.Replace("{{USERNAME}}", UserDisplay.Sql("u", "up")), userId, fromDate, toDate, search);

        public List<TxnWiseLedgerRow> GetVendorLedger(int? apiId, DateTime fromDate, DateTime toDate, string search) =>
            Run(VendorSql, apiId, fromDate, toDate, search);

        private List<TxnWiseLedgerRow> Run(string sql, int? partyId, DateTime fromDate, DateTime toDate, string search)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<TxnWiseLedgerRow>(sql, new
                {
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    PartyId  = partyId,
                    Search   = string.IsNullOrWhiteSpace(search) ? null : search.Trim()
                }, commandTimeout: 120).ToList();
        }
    }
}
