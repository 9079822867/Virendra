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
    /// Balance Sheet (client item #17). Vendor and user balances come from the ledgers
    /// (ApiWalletTxn / TxnLedger / TxnLedgerCredit: CL_Bal of the last row before the cut-off);
    /// bank balances and extra expenses are entered by the admin (BankClosingBalance / ExtraExpense,
    /// see Database/AddBalanceSheet.sql).
    /// </summary>
    public class BalanceSheetRepository
    {
        private const int TxnTypeRecharge = 1;
        private const int TxnTypeWallet   = 4;

        private readonly string _conn;

        public BalanceSheetRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        public BalanceSheetViewModel Build(DateTime fromDate, DateTime toDate)
        {
            DateTime openCut  = fromDate.Date;              // balances at the start of From date
            DateTime closeCut = toDate.Date.AddDays(1);     // balances at the end of To date

            var m = new BalanceSheetViewModel { FromDate = fromDate.Date, ToDate = toDate.Date };

            using (var c = new SqlConnection(_conn))
            {
                m.Vendors = c.Query<BalanceSheetVendorRow>(@"
                    SELECT a.Id AS ApiId, a.ApiName AS VendorName,
                           ISNULL(op.CL_Bal, 0) AS Opening,
                           ISNULL(cl.CL_Bal, 0) AS Closing,
                           ISNULL(f.Sent, 0)      AS Sent,
                           ISNULL(f.Incentive, 0) AS Incentive,
                           ISNULL(f.Received, 0)  AS Received,
                           ISNULL(f.Used, 0)      AS Used
                    FROM ApiSource a
                    OUTER APPLY (SELECT TOP 1 w.CL_Bal FROM ApiWalletTxn w WITH (NOLOCK)
                                 WHERE w.ApiId = a.Id AND w.TxnDate < @OpenCut ORDER BY w.Id DESC) op
                    OUTER APPLY (SELECT TOP 1 w.CL_Bal FROM ApiWalletTxn w WITH (NOLOCK)
                                 WHERE w.ApiId = a.Id AND w.TxnDate < @CloseCut ORDER BY w.Id DESC) cl
                    OUTER APPLY (SELECT
                                    SUM(CASE WHEN w.TxnTypeId = @Wallet THEN w.CR_Amt ELSE 0 END)              AS Sent,
                                    SUM(CASE WHEN w.TxnTypeId = @Wallet THEN ISNULL(w.Ins_Amt, 0) ELSE 0 END)  AS Incentive,
                                    SUM(CASE WHEN w.TxnTypeId = @Wallet THEN w.DB_Amt ELSE 0 END)              AS Received,
                                    SUM(CASE WHEN w.TxnTypeId = @Recharge
                                             THEN w.DB_Amt - w.CR_Amt - ISNULL(w.Ins_Amt, 0) ELSE 0 END)     AS Used
                                 FROM ApiWalletTxn w WITH (NOLOCK)
                                 WHERE w.ApiId = a.Id AND w.TxnDate >= @OpenCut AND w.TxnDate < @CloseCut) f
                    WHERE a.IsActive = 1 OR op.CL_Bal <> 0 OR cl.CL_Bal <> 0 OR f.Sent IS NOT NULL
                    ORDER BY a.ApiName",
                    new { OpenCut = openCut, CloseCut = closeCut, Wallet = TxnTypeWallet, Recharge = TxnTypeRecharge }).ToList();

                m.Banks = c.Query<BalanceSheetBankRow>(@"
                    SELECT b.Id AS BankAccountId, b.BankName, b.AccountNo,
                           op.ClosingBal AS Opening, op.BalDate AS OpeningDate,
                           cl.ClosingBal AS Closing, cl.BalDate AS ClosingDate,
                           ex.ClosingBal AS EnteredForDate
                    FROM BankAccount b
                    OUTER APPLY (SELECT TOP 1 x.ClosingBal, x.BalDate FROM BankClosingBalance x
                                 WHERE x.BankAccountId = b.Id AND x.BalDate < @FromDate ORDER BY x.BalDate DESC) op
                    OUTER APPLY (SELECT TOP 1 x.ClosingBal, x.BalDate FROM BankClosingBalance x
                                 WHERE x.BankAccountId = b.Id AND x.BalDate <= @ToDate ORDER BY x.BalDate DESC) cl
                    OUTER APPLY (SELECT x.ClosingBal FROM BankClosingBalance x
                                 WHERE x.BankAccountId = b.Id AND x.BalDate = @ToDate) ex
                    ORDER BY b.BankName, b.Id",
                    new { FromDate = m.FromDate, ToDate = m.ToDate }).ToList();

                m.UsersOpening = GetUserTotals(c, openCut);
                m.UsersClosing = GetUserTotals(c, closeCut);

                m.UserFlow = c.QuerySingle<BalanceSheetUserFlow>(@"
                    SELECT ISNULL(SUM(t.CR_Amt), 0) AS FundAdded,
                           ISNULL(SUM(t.DB_Amt), 0) AS FundDeducted
                    FROM TxnLedger t WITH (NOLOCK)
                    WHERE t.TxnTypeId = @Wallet AND t.TxnDate >= @OpenCut AND t.TxnDate < @CloseCut",
                    new { OpenCut = openCut, CloseCut = closeCut, Wallet = TxnTypeWallet });

                m.Expenses = GetExpenses(c, m.FromDate, m.ToDate);
            }

            // Recharge commission / profit exactly as the Daybook reports count it.
            var rows = new DaybookRepository().GetDaybook(DaybookMode.Vendor, m.FromDate, m.ToDate, null, null, null);
            m.Recharge = new DaybookViewModel { Items = rows }.Total;
            return m;
        }

        private static BalanceSheetUserTotals GetUserTotals(SqlConnection c, DateTime cut)
        {
            return c.QuerySingle<BalanceSheetUserTotals>(@"
                SELECT ISNULL(SUM(w.CL_Bal), 0)                          AS WalletBalance,
                       SUM(CASE WHEN w.CL_Bal <> 0 THEN 1 ELSE 0 END)    AS WalletUsers,
                       ISNULL(SUM(o.CL_Bal), 0)                          AS OutstandingBalance,
                       SUM(CASE WHEN o.CL_Bal <> 0 THEN 1 ELSE 0 END)    AS OutstandingUsers
                FROM [User] u
                OUTER APPLY (SELECT TOP 1 t.CL_Bal FROM TxnLedger t WITH (NOLOCK)
                             WHERE t.UserId = u.Id AND t.TxnDate < @Cut ORDER BY t.Id DESC) w
                OUTER APPLY (SELECT TOP 1 t.CL_Bal FROM TxnLedgerCredit t WITH (NOLOCK)
                             WHERE t.UserId = u.Id AND t.TxnDate < @Cut ORDER BY t.Id DESC) o",
                new { Cut = cut }, commandTimeout: 120);
        }

        private static List<ExtraExpense> GetExpenses(SqlConnection c, DateTime fromDate, DateTime toDate)
        {
            return c.Query<ExtraExpense>(@"
                SELECT e.Id, e.ExpDate, e.Category, e.Amount, e.BankAccountId, e.Remark, e.AddedDate,
                       b.BankName, ab.Username AS AddedBy
                FROM ExtraExpense e
                LEFT JOIN BankAccount b ON b.Id = e.BankAccountId
                LEFT JOIN [User]     ab ON ab.Id = e.AddedById
                WHERE e.IsDeleted = 0 AND e.ExpDate >= @FromDate AND e.ExpDate <= @ToDate
                ORDER BY e.ExpDate DESC, e.Id DESC",
                new { FromDate = fromDate, ToDate = toDate }).ToList();
        }

        /// <summary>Saves the closing balance of each bank account for one day (blank = leave as is).</summary>
        public int SaveBankBalances(DateTime balDate, IDictionary<int, decimal> balances, int byUserId)
        {
            if (balances == null || balances.Count == 0) return 0;

            using (var c = new SqlConnection(_conn))
            {
                c.Open();
                using (var tx = c.BeginTransaction())
                {
                    int n = 0;
                    foreach (var kv in balances)
                    {
                        n += c.Execute(@"
                            IF EXISTS (SELECT 1 FROM BankAccount WHERE Id = @BankId)
                            BEGIN
                                UPDATE BankClosingBalance WITH (UPDLOCK, SERIALIZABLE)
                                SET ClosingBal = @Bal, UpdatedById = @By, UpdatedDate = GETDATE()
                                WHERE BankAccountId = @BankId AND BalDate = @BalDate;

                                IF @@ROWCOUNT = 0
                                    INSERT INTO BankClosingBalance (BankAccountId, BalDate, ClosingBal, AddedById)
                                    VALUES (@BankId, @BalDate, @Bal, @By);
                            END",
                            new { BankId = kv.Key, BalDate = balDate.Date, Bal = kv.Value, By = byUserId > 0 ? byUserId : (int?)null }, tx) > 0 ? 1 : 0;
                    }
                    tx.Commit();
                    return n;
                }
            }
        }

        public void AddExpense(ExtraExpense e, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO ExtraExpense (ExpDate, Category, Amount, BankAccountId, Remark, AddedById)
                    VALUES (@ExpDate, @Category, @Amount, @BankAccountId, @Remark, @By)",
                    new
                    {
                        ExpDate = e.ExpDate.Date,
                        Category = e.Category.Trim(),
                        e.Amount,
                        BankAccountId = e.BankAccountId > 0 ? e.BankAccountId : null,
                        Remark = string.IsNullOrWhiteSpace(e.Remark) ? null : e.Remark.Trim(),
                        By = byUserId > 0 ? byUserId : (int?)null
                    });
        }

        /// <summary>Soft delete, so the record of who added / removed it stays.</summary>
        public bool DeleteExpense(int id, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Execute(@"
                    UPDATE ExtraExpense SET IsDeleted = 1, DeletedById = @By, DeletedDate = GETDATE()
                    WHERE Id = @Id AND IsDeleted = 0",
                    new { Id = id, By = byUserId > 0 ? byUserId : (int?)null }) > 0;
        }
    }
}
