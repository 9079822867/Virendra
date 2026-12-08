using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>InvoiceSetting, CustomerInvoice (monthly GST invoices) and VendorInvoice (uploaded files).</summary>
    public class InvoiceRepository
    {
        private readonly string _conn;

        public InvoiceRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        /// <summary>
        /// Wallet billing = money loaded into the wallet: TxnLedger wallet rows (TxnTypeId 4) of type
        /// 10 Request, 11 Auto Request, 12 Deposit (credits) less 9 Withdrawal (debits). Refunds,
        /// commission and cashback are not billing.
        /// </summary>
        private const string BillingWhere = @"
                t.TxnTypeId = 4 AND t.AmtTypeId IN (9, 10, 11, 12)";
        private const string BillingAmount = "ISNULL(SUM(t.CR_Amt), 0) - ISNULL(SUM(t.DB_Amt), 0)";
        private const string LoadCount     = "SUM(CASE WHEN t.CR_Amt > 0 THEN 1 ELSE 0 END)";

        // ── Settings ─────────────────────────────────────────────────────────

        public InvoiceSetting GetSetting()
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<InvoiceSetting>("SELECT * FROM InvoiceSetting WHERE Id = 1")
                       ?? new InvoiceSetting();
        }

        public void SaveSetting(InvoiceSetting s, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    IF NOT EXISTS (SELECT 1 FROM InvoiceSetting WHERE Id = 1)
                        INSERT INTO InvoiceSetting (Id, GstRate, InvoicePrefix) VALUES (1, 18, 'INV');
                    UPDATE InvoiceSetting
                    SET CompanyName = @CompanyName, GSTIN = @GSTIN, PAN = @PAN, Address = @Address,
                        StateName = @StateName, StateCode = @StateCode, Phone = @Phone, Email = @Email,
                        SacCode = @SacCode, ItemName = @ItemName, GstRate = @GstRate,
                        InvoicePrefix = @InvoicePrefix, BankDetails = @BankDetails, Terms = @Terms,
                        UpdatedDate = GETDATE(), UpdatedById = @By
                    WHERE Id = 1",
                    new
                    {
                        CompanyName = T(s.CompanyName), GSTIN = T(s.GSTIN)?.ToUpperInvariant(), PAN = T(s.PAN)?.ToUpperInvariant(),
                        Address = T(s.Address), StateName = T(s.StateName), StateCode = T(s.StateCode),
                        Phone = T(s.Phone), Email = T(s.Email), SacCode = T(s.SacCode), ItemName = T(s.ItemName),
                        s.GstRate, InvoicePrefix = T(s.InvoicePrefix)?.ToUpperInvariant() ?? "INV",
                        BankDetails = T(s.BankDetails), Terms = T(s.Terms), By = byUserId
                    });
        }

        // ── Customer billing / invoices ──────────────────────────────────────

        /// <summary>The user's GST number from UserProfile (null when none).</summary>
        public string GetUserGst(int userId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<string>(
                    "SELECT TOP 1 NULLIF(LTRIM(RTRIM(GSTNumber)), '') FROM UserProfile WHERE UserId = @U", new { U = userId });
        }

        /// <summary>One user's billing per month (last <paramref name="months"/> months, current month included).</summary>
        public List<BillingMonth> GetUserBilling(int userId, int months = 12)
        {
            DateTime first = MonthStart(DateTime.Today).AddMonths(-(months - 1));
            string sql = @"
                WITH B AS (
                    SELECT DATEFROMPARTS(YEAR(t.TxnDate), MONTH(t.TxnDate), 1) AS InvMonth,
                           " + BillingAmount + @" AS Billing, " + LoadCount + @" AS LoadCount
                    FROM TxnLedger t
                    WHERE t.UserId = @U AND " + BillingWhere + @" AND t.TxnDate >= @From
                    GROUP BY DATEFROMPARTS(YEAR(t.TxnDate), MONTH(t.TxnDate), 1)
                )
                SELECT @U AS UserId, COALESCE(B.InvMonth, ci.InvMonth) AS InvMonth,
                       ISNULL(B.Billing, 0) AS Billing, ISNULL(B.LoadCount, 0) AS LoadCount,
                       ci.Id AS InvoiceId, ci.InvoiceNo, ci.TotalAmount AS InvoiceTotal
                FROM B
                FULL JOIN (SELECT * FROM CustomerInvoice WHERE UserId = @U AND IsCancelled = 0 AND InvMonth >= @From) ci
                       ON ci.InvMonth = B.InvMonth
                ORDER BY 2 DESC";
            using (var c = new SqlConnection(_conn))
                return c.Query<BillingMonth>(sql, new { U = userId, From = first }).ToList();
        }

        /// <summary>Admin: every customer with a GST number and billing in the month (or an invoice for it).</summary>
        public List<BillingMonth> GetMonthBilling(DateTime month, int? userId)
        {
            DateTime from = MonthStart(month);
            string sql = @"
                WITH B AS (
                    SELECT t.UserId, " + BillingAmount + @" AS Billing, " + LoadCount + @" AS LoadCount
                    FROM TxnLedger t
                    WHERE " + BillingWhere + @" AND t.TxnDate >= @From AND t.TxnDate < DATEADD(MONTH, 1, @From)
                      AND (@UserId IS NULL OR t.UserId = @UserId)
                    GROUP BY t.UserId
                ),
                I AS (SELECT * FROM CustomerInvoice WHERE InvMonth = @From AND IsCancelled = 0
                                                      AND (@UserId IS NULL OR UserId = @UserId))
                SELECT u.Id AS UserId, " + UserDisplay.Sql() + @" AS UserName,
                       NULLIF(LTRIM(RTRIM(gp.GSTNumber)), '') AS GSTNumber, @From AS InvMonth,
                       ISNULL(B.Billing, 0) AS Billing, ISNULL(B.LoadCount, 0) AS LoadCount,
                       I.Id AS InvoiceId, I.InvoiceNo, I.TotalAmount AS InvoiceTotal
                FROM B
                FULL JOIN I ON I.UserId = B.UserId
                JOIN [User] u ON u.Id = COALESCE(B.UserId, I.UserId)
                " + UserDisplay.ProfileApply() + @"
                OUTER APPLY (SELECT TOP 1 p.GSTNumber FROM UserProfile p WHERE p.UserId = u.Id) gp
                WHERE I.Id IS NOT NULL OR NULLIF(LTRIM(RTRIM(gp.GSTNumber)), '') IS NOT NULL
                ORDER BY ISNULL(B.Billing, 0) DESC";
            using (var c = new SqlConnection(_conn))
                return c.Query<BillingMonth>(sql, new { From = from, UserId = userId }).ToList();
        }

        public CustomerInvoice GetInvoice(int id)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<CustomerInvoice>("SELECT * FROM CustomerInvoice WHERE Id = @Id", new { Id = id });
        }

        /// <summary>
        /// Issues (or returns the already issued) invoice of a closed month for a GST customer.
        /// Returns null with <paramref name="error"/> set when it cannot be issued.
        /// Amount and buyer details are frozen into the row; the number is the next in the
        /// financial year: PREFIX/YY-YY/00001.
        /// </summary>
        public CustomerInvoice Issue(int userId, DateTime month, int byUserId, out string error)
        {
            error = null;
            DateTime from = MonthStart(month);
            if (from >= MonthStart(DateTime.Today)) { error = "The invoice is issued after the month ends."; return null; }

            var seller = GetSetting();
            using (var c = new SqlConnection(_conn))
            {
                c.Open();
                using (var tx = c.BeginTransaction(IsolationLevel.Serializable))
                {
                    var existing = c.QueryFirstOrDefault<CustomerInvoice>(
                        "SELECT * FROM CustomerInvoice WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @U AND InvMonth = @M AND IsCancelled = 0",
                        new { U = userId, M = from }, tx);
                    if (existing != null) { tx.Commit(); return existing; }

                    var buyer = c.QueryFirstOrDefault(@"
                        SELECT COALESCE(NULLIF(LTRIM(RTRIM(p.ORGName)), ''), NULLIF(LTRIM(RTRIM(p.FullName)), ''), u.Username) AS Name,
                               UPPER(NULLIF(LTRIM(RTRIM(p.GSTNumber)), '')) AS GSTIN,
                               COALESCE(NULLIF(LTRIM(RTRIM(p.GSTRegAddress)), ''),
                                        NULLIF(LTRIM(RTRIM(CONCAT(p.Address, CASE WHEN p.City IS NULL THEN '' ELSE ', ' + p.City END,
                                                                   CASE WHEN p.Pincode IS NULL THEN '' ELSE ' - ' + p.Pincode END))), '')) AS Address
                        FROM [User] u
                        OUTER APPLY (SELECT TOP 1 * FROM UserProfile x WHERE x.UserId = u.Id) p
                        WHERE u.Id = @U", new { U = userId }, tx);
                    if (buyer == null) { error = "User not found."; return null; }
                    string gstin = buyer.GSTIN;
                    if (string.IsNullOrEmpty(gstin)) { error = "This customer has no GST number in the profile."; return null; }

                    var bill = c.QueryFirst(@"
                        SELECT " + BillingAmount + @" AS Billing, ISNULL(" + LoadCount + @", 0) AS Loads
                        FROM TxnLedger t
                        WHERE t.UserId = @U AND " + BillingWhere + @"
                          AND t.TxnDate >= @From AND t.TxnDate < DATEADD(MONTH, 1, @From)",
                        new { U = userId, From = from }, tx);
                    decimal gross = Math.Round((decimal)bill.Billing, 2);
                    if (gross <= 0) { error = "No wallet billing in " + from.ToString("MMM yyyy") + "."; return null; }

                    // GST inclusive: split the billed amount into taxable value + tax
                    decimal rate    = seller.GstRate;
                    decimal taxable = Math.Round(gross * 100m / (100m + rate), 2);
                    decimal tax     = gross - taxable;
                    string buyerState = gstin.Length >= 2 ? gstin.Substring(0, 2) : null;
                    bool intra = seller.SellerStateCode == null || seller.SellerStateCode == buyerState;
                    decimal cgst = intra ? Math.Round(tax / 2m, 2) : 0m;
                    decimal sgst = intra ? tax - cgst : 0m;
                    decimal igst = intra ? 0m : tax;

                    // Financial year of the billed month (Apr-Mar), e.g. 26-27
                    int fyStart = from.Month >= 4 ? from.Year : from.Year - 1;
                    string head = (seller.InvoicePrefix ?? "INV") + "/" + (fyStart % 100).ToString("00") + "-" + ((fyStart + 1) % 100).ToString("00") + "/";
                    int last = c.ExecuteScalar<int?>(@"
                        SELECT MAX(TRY_CAST(SUBSTRING(InvoiceNo, LEN(@Head) + 1, 10) AS INT))
                        FROM CustomerInvoice WITH (UPDLOCK, HOLDLOCK) WHERE InvoiceNo LIKE @Head + '%'",
                        new { Head = head }, tx) ?? 0;
                    string number = head + (last + 1).ToString("00000");

                    int id = c.ExecuteScalar<int>(@"
                        INSERT INTO CustomerInvoice
                            (InvoiceNo, UserId, InvMonth, InvoiceDate, GrossAmount, TaxableAmount, GstRate,
                             CGST, SGST, IGST, TotalAmount, LoadCount, BuyerName, BuyerGSTIN, BuyerAddress,
                             BuyerStateCode, AddedDate, AddedById)
                        VALUES
                            (@No, @U, @M, @InvDate, @Gross, @Taxable, @Rate, @Cgst, @Sgst, @Igst, @Gross, @Loads,
                             @BName, @BGst, @BAddr, @BState, GETDATE(), @By);
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new
                        {
                            No = number, U = userId, M = from, InvDate = from.AddMonths(1).AddDays(-1),
                            Gross = gross, Taxable = taxable, Rate = rate, Cgst = cgst, Sgst = sgst, Igst = igst,
                            Loads = (int)bill.Loads, BName = (string)buyer.Name, BGst = gstin,
                            BAddr = (string)buyer.Address, BState = buyerState, By = byUserId
                        }, tx);
                    tx.Commit();
                    return GetInvoice(id);
                }
            }
        }

        /// <summary>Cancels an invoice (kept for the record); the month can then be issued again.</summary>
        public void Cancel(int id, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"UPDATE CustomerInvoice SET IsCancelled = 1, CancelledDate = GETDATE(), CancelledById = @By
                            WHERE Id = @Id AND IsCancelled = 0", new { Id = id, By = byUserId });
        }

        // ── Vendor invoices ──────────────────────────────────────────────────

        public List<VendorInvoice> GetVendorInvoices(DateTime? month, int? apiId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<VendorInvoice>(@"
                    SELECT v.*, a.ApiName AS VendorName, ab.Username AS AddedBy
                    FROM VendorInvoice v
                    LEFT JOIN ApiSource a ON a.Id = v.ApiId
                    LEFT JOIN [User] ab   ON ab.Id = v.AddedById
                    WHERE (@M IS NULL OR v.InvMonth = @M) AND (@A IS NULL OR v.ApiId = @A)
                    ORDER BY v.InvMonth DESC, a.ApiName, v.Id DESC",
                    new { M = month.HasValue ? MonthStart(month.Value) : (DateTime?)null, A = apiId }).ToList();
        }

        public List<VendorMonthStatus> GetVendorMonthStatus(DateTime month)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<VendorMonthStatus>(@"
                    SELECT a.Id AS ApiId, a.ApiName AS VendorName, a.IsActive,
                           COUNT(v.Id) AS Files, ISNULL(SUM(v.TotalAmount), 0) AS Total
                    FROM ApiSource a
                    LEFT JOIN VendorInvoice v ON v.ApiId = a.Id AND v.InvMonth = @M
                    GROUP BY a.Id, a.ApiName, a.IsActive
                    ORDER BY a.IsActive DESC, a.ApiName",
                    new { M = MonthStart(month) }).ToList();
        }

        public VendorInvoice GetVendorInvoice(int id)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<VendorInvoice>(@"
                    SELECT v.*, a.ApiName AS VendorName FROM VendorInvoice v
                    LEFT JOIN ApiSource a ON a.Id = v.ApiId WHERE v.Id = @Id", new { Id = id });
        }

        public int AddVendorInvoice(VendorInvoice v)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int>(@"
                    INSERT INTO VendorInvoice
                        (ApiId, InvMonth, InvoiceNo, InvoiceDate, TaxableAmount, GstAmount, TotalAmount,
                         FileName, OriginalName, Remark, AddedDate, AddedById)
                    VALUES
                        (@ApiId, @InvMonth, @InvoiceNo, @InvoiceDate, @TaxableAmount, @GstAmount, @TotalAmount,
                         @FileName, @OriginalName, @Remark, GETDATE(), @AddedById);
                    SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    new
                    {
                        v.ApiId, InvMonth = MonthStart(v.InvMonth), InvoiceNo = T(v.InvoiceNo), v.InvoiceDate,
                        v.TaxableAmount, v.GstAmount, v.TotalAmount, v.FileName, v.OriginalName,
                        Remark = T(v.Remark), v.AddedById
                    });
        }

        public void DeleteVendorInvoice(int id)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute("DELETE FROM VendorInvoice WHERE Id = @Id", new { Id = id });
        }

        public List<LookupItem> GetVendors()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<LookupItem>("SELECT Id, ApiName AS Name FROM ApiSource ORDER BY ApiName").ToList();
        }

        public static DateTime MonthStart(DateTime d) => new DateTime(d.Year, d.Month, 1);

        private static string T(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
