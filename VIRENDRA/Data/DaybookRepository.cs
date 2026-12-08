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
    /// Daybook reports: recharges of a date range summed per user / vendor / operator.
    /// Recharge.StatusId: 1 = Success, 2 = Failed, anything else = Pending/Hold.
    /// UserDebit / VendorDebit are taken from the ledgers (TxnLedger / ApiWalletTxn) of
    /// successful recharges, so commission and surcharge are exactly what was booked.
    /// </summary>
    public class DaybookRepository
    {
        private readonly string _conn;

        public DaybookRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        public List<DaybookRow> GetDaybook(DaybookMode mode, DateTime fromDate, DateTime toDate,
            int? userId, int? apiId, int? opId)
        {
            // Fixed column sets per mode — never built from user input.
            var select = new List<string>();
            var group  = new List<string>();
            var order  = new List<string>();

            if (mode == DaybookMode.Vendor || mode == DaybookMode.VendorUserOperator)
            {
                select.Add("R.ApiId, ISNULL(a.ApiName, '-') AS VendorName");
                group.Add("R.ApiId, a.ApiName");
                order.Add("a.ApiName");
            }
            if (mode != DaybookMode.Vendor)
            {
                select.Add("R.UserId, ISNULL(CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id), '-') AS UserName");
                group.Add("R.UserId, u.Id, u.Username, up.FullName, up.ORGName");
                order.Add("UserName");
            }
            if (mode == DaybookMode.UserOperator || mode == DaybookMode.VendorUserOperator)
            {
                select.Add("R.OpId, ISNULL(o.Name, '-') AS OperatorName");
                group.Add("R.OpId, o.Name");
                order.Add("o.Name");
            }

            string sql = @"
                WITH R AS (
                    SELECT r.Id, r.UserId, r.ApiId, r.OpId, r.Amount, r.StatusId
                    FROM Recharge r WITH (NOLOCK)
                    WHERE r.RequestTime >= @FromDate
                      AND r.RequestTime <  DATEADD(DAY, 1, @ToDate)
                      AND (@UserId IS NULL OR r.UserId = @UserId)
                      AND (@ApiId  IS NULL OR r.ApiId  = @ApiId)
                      AND (@OpId   IS NULL OR r.OpId   = @OpId)
                ),
                UL AS (
                    SELECT t.RecId, SUM(t.DB_Amt - t.CR_Amt) AS Amt
                    FROM TxnLedger t WITH (NOLOCK)
                    INNER JOIN R ON R.Id = t.RecId AND R.StatusId = 1
                    GROUP BY t.RecId
                ),
                VL AS (
                    SELECT w.RecId, SUM(w.DB_Amt - w.CR_Amt - ISNULL(w.Ins_Amt, 0)) AS Amt
                    FROM ApiWalletTxn w WITH (NOLOCK)
                    INNER JOIN R ON R.Id = w.RecId AND R.StatusId = 1
                    GROUP BY w.RecId
                )
                SELECT " + string.Join(", ", select) + @",
                    COUNT(*)                                                     AS TotalCount,
                    ISNULL(SUM(R.Amount), 0)                                     AS TotalAmount,
                    SUM(CASE WHEN R.StatusId = 1 THEN 1 ELSE 0 END)              AS SuccessCount,
                    ISNULL(SUM(CASE WHEN R.StatusId = 1 THEN R.Amount END), 0)   AS SuccessAmount,
                    SUM(CASE WHEN R.StatusId = 2 THEN 1 ELSE 0 END)              AS FailedCount,
                    ISNULL(SUM(CASE WHEN R.StatusId = 2 THEN R.Amount END), 0)   AS FailedAmount,
                    SUM(CASE WHEN R.StatusId NOT IN (1, 2) THEN 1 ELSE 0 END)    AS PendingCount,
                    ISNULL(SUM(CASE WHEN R.StatusId NOT IN (1, 2) THEN R.Amount END), 0) AS PendingAmount,
                    ISNULL(SUM(UL.Amt), 0)                                       AS UserDebit,
                    ISNULL(SUM(VL.Amt), 0)                                       AS VendorDebit
                FROM R
                LEFT JOIN UL           ON UL.RecId = R.Id
                LEFT JOIN VL           ON VL.RecId = R.Id
                LEFT JOIN [User]    u  ON u.Id = R.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up
                LEFT JOIN ApiSource a  ON a.Id = R.ApiId
                LEFT JOIN [Operator] o ON o.Id = R.OpId
                GROUP BY " + string.Join(", ", group) + @"
                ORDER BY " + string.Join(", ", order);

            using (var c = new SqlConnection(_conn))
            {
                var rows = c.Query<DaybookRow>(sql, new
                {
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    UserId   = userId,
                    ApiId    = apiId,
                    OpId     = opId
                }, commandTimeout: 120).ToList();

                for (int i = 0; i < rows.Count; i++) rows[i].SrNo = i + 1;
                return rows;
            }
        }

        /// <summary>
        /// Commission report: successful recharges only, summed by operator / vendor / user / day.
        /// A recharge with no ledger row on a side counts as debited the full amount there (no commission),
        /// so missing ledger data never inflates commission or profit.
        /// </summary>
        public List<DaybookRow> GetCommissionReport(string groupBy, DateTime fromDate, DateTime toDate,
            int? userId, int? apiId, int? opId)
        {
            // Fixed expressions per option — never built from user input.
            string key, group, order;
            switch (groupBy)
            {
                case "vendor":
                    key = "ISNULL(a.ApiName, '-')"; group = "a.ApiName"; order = "SUM(R.Amount) DESC"; break;
                case "user":
                    key   = "ISNULL(CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id), '-')";
                    group = "u.Id, u.Username, up.FullName, up.ORGName"; order = "SUM(R.Amount) DESC"; break;
                case "date":
                    key = "CONVERT(VARCHAR(10), R.Day, 105)"; group = "R.Day"; order = "R.Day"; break;
                default:
                    key = "ISNULL(o.Name, '-')"; group = "o.Name"; order = "SUM(R.Amount) DESC"; break;
            }

            string sql = @"
                WITH R AS (
                    SELECT r.Id, r.UserId, r.ApiId, r.OpId, r.Amount, CAST(r.RequestTime AS DATE) AS Day
                    FROM Recharge r WITH (NOLOCK)
                    WHERE r.StatusId = 1
                      AND r.RequestTime >= @FromDate
                      AND r.RequestTime <  DATEADD(DAY, 1, @ToDate)
                      AND (@UserId IS NULL OR r.UserId = @UserId)
                      AND (@ApiId  IS NULL OR r.ApiId  = @ApiId)
                      AND (@OpId   IS NULL OR r.OpId   = @OpId)
                ),
                UL AS (
                    SELECT t.RecId, SUM(t.DB_Amt - t.CR_Amt) AS Amt
                    FROM TxnLedger t WITH (NOLOCK)
                    INNER JOIN R ON R.Id = t.RecId
                    GROUP BY t.RecId
                ),
                VL AS (
                    SELECT w.RecId, SUM(w.DB_Amt - w.CR_Amt - ISNULL(w.Ins_Amt, 0)) AS Amt
                    FROM ApiWalletTxn w WITH (NOLOCK)
                    INNER JOIN R ON R.Id = w.RecId
                    GROUP BY w.RecId
                )
                SELECT " + key + @"                            AS GroupName,
                    COUNT(*)                                      AS SuccessCount,
                    ISNULL(SUM(R.Amount), 0)                      AS SuccessAmount,
                    ISNULL(SUM(ISNULL(UL.Amt, R.Amount)), 0)      AS UserDebit,
                    ISNULL(SUM(ISNULL(VL.Amt, R.Amount)), 0)      AS VendorDebit
                FROM R
                LEFT JOIN UL           ON UL.RecId = R.Id
                LEFT JOIN VL           ON VL.RecId = R.Id
                LEFT JOIN [User]    u  ON u.Id = R.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up
                LEFT JOIN ApiSource a  ON a.Id = R.ApiId
                LEFT JOIN [Operator] o ON o.Id = R.OpId
                GROUP BY " + group + @"
                ORDER BY " + order;

            using (var c = new SqlConnection(_conn))
            {
                var rows = c.Query<DaybookRow>(sql, new
                {
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    UserId   = userId,
                    ApiId    = apiId,
                    OpId     = opId
                }, commandTimeout: 120).ToList();

                for (int i = 0; i < rows.Count; i++) rows[i].SrNo = i + 1;
                return rows;
            }
        }

        public List<LookupOption> GetUsers() => UserDisplay.GetUsers();   // "Name - Company - Id"

        public List<LookupOption> GetVendors()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<LookupOption>(
                    "SELECT Id, ApiName AS Name FROM ApiSource ORDER BY ApiName").ToList();
        }

        public List<LookupOption> GetOperators()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<LookupOption>(
                    "SELECT Id, Name FROM [Operator] ORDER BY Name").ToList();
        }
    }
}
