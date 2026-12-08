using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace VIRENDRA.Models
{
    /// <summary>One vendor's wallet balance at the opening and the closing of the period (ApiWalletTxn.CL_Bal).</summary>
    public class BalanceSheetVendorRow
    {
        public int     ApiId      { get; set; }
        public string  VendorName { get; set; }
        public decimal Opening    { get; set; }
        public decimal Closing    { get; set; }

        // Wallet entries of the period (TxnTypeId 4): what we sent / incentive given / money taken back.
        public decimal Sent       { get; set; }
        public decimal Incentive  { get; set; }
        public decimal Received   { get; set; }
        /// <summary>Net recharge debit of the period (recharges minus refunds).</summary>
        public decimal Used       { get; set; }

        public decimal Billing => Sent + Incentive - Received;
    }

    /// <summary>One bank account's closing balance, as entered by the admin (BankClosingBalance).</summary>
    public class BalanceSheetBankRow
    {
        public int       BankAccountId { get; set; }
        public string    BankName      { get; set; }
        public string    AccountNo     { get; set; }
        public decimal?  Opening       { get; set; }
        public DateTime? OpeningDate   { get; set; }
        public decimal?  Closing       { get; set; }
        public DateTime? ClosingDate   { get; set; }
        /// <summary>Value entered for exactly the sheet's To date (shown in the edit box).</summary>
        public decimal?  EnteredForDate { get; set; }

        public string AccountLabel =>
            string.IsNullOrWhiteSpace(AccountNo) ? BankName
            : BankName + " - " + (AccountNo.Length > 4 ? "XX" + AccountNo.Substring(AccountNo.Length - 4) : AccountNo);
    }

    /// <summary>All users' wallet and outstanding (credit) balances at one moment.</summary>
    public class BalanceSheetUserTotals
    {
        public decimal WalletBalance      { get; set; }
        public int     WalletUsers        { get; set; }
        public decimal OutstandingBalance { get; set; }
        public int     OutstandingUsers   { get; set; }
    }

    /// <summary>User wallet entries of the period (TxnLedger TxnTypeId 4).</summary>
    public class BalanceSheetUserFlow
    {
        public decimal FundAdded    { get; set; }
        public decimal FundDeducted { get; set; }
        public decimal Net => FundAdded - FundDeducted;
    }

    public class ExtraExpense
    {
        public int      Id            { get; set; }

        [Required(ErrorMessage = "Date is required.")]
        [DataType(DataType.Date)]
        public DateTime ExpDate       { get; set; } = DateTime.Today;

        [Required(ErrorMessage = "Expense type is required.")]
        [StringLength(50)]
        public string   Category      { get; set; }

        [Range(0.01, 100000000, ErrorMessage = "Amount must be more than 0.")]
        public decimal  Amount        { get; set; }

        public int?     BankAccountId { get; set; }

        [StringLength(300)]
        public string   Remark        { get; set; }

        public DateTime AddedDate     { get; set; }
        public string   BankName      { get; set; }   // JOIN-populated
        public string   AddedBy       { get; set; }   // JOIN-populated
    }

    public class BalanceSheetViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate   { get; set; }

        public List<BalanceSheetVendorRow> Vendors  { get; set; } = new List<BalanceSheetVendorRow>();
        public List<BalanceSheetBankRow>   Banks    { get; set; } = new List<BalanceSheetBankRow>();
        public List<ExtraExpense>          Expenses { get; set; } = new List<ExtraExpense>();

        public BalanceSheetUserTotals UsersOpening { get; set; } = new BalanceSheetUserTotals();
        public BalanceSheetUserTotals UsersClosing { get; set; } = new BalanceSheetUserTotals();
        public BalanceSheetUserFlow   UserFlow     { get; set; } = new BalanceSheetUserFlow();

        /// <summary>Successful recharges of the period, as the Daybook counts them.</summary>
        public DaybookRow Recharge { get; set; } = new DaybookRow();

        public bool CanEnterBank => ToDate <= DateTime.Today;
        public static readonly string[] ExpenseCategories =
            { "Server Payment", "Domain / Hosting", "SMS", "Salary", "Office Rent", "Electricity", "Internet", "Bank Charges", "GST / Tax", "Other" };

        // ── Closing position ────────────────────────────────────────────
        public decimal VendorOpening  => Vendors.Sum(v => v.Opening);
        public decimal VendorClosing  => Vendors.Sum(v => v.Closing);
        public decimal BankOpening    => Banks.Sum(b => b.Opening ?? 0);
        public decimal BankClosing    => Banks.Sum(b => b.Closing ?? 0);
        public bool    BankMissing    => Banks.Any(b => b.Closing == null);
        public bool    BankOpeningMissing => Banks.Any(b => b.Opening == null);

        /// <summary>What we hold (vendor wallets + banks + credit given to users) minus what we owe users.</summary>
        public decimal OpeningDifference => VendorOpening + BankOpening + UsersOpening.OutstandingBalance - UsersOpening.WalletBalance;
        public decimal ClosingDifference => VendorClosing + BankClosing + UsersClosing.OutstandingBalance - UsersClosing.WalletBalance;

        // ── Period ──────────────────────────────────────────────────────
        public decimal VendorBilling  => Vendors.Sum(v => v.Billing);
        public decimal VendorUsed     => Vendors.Sum(v => v.Used);
        public decimal TotalExpenses  => Expenses.Sum(e => e.Amount);
        public decimal CompanyProfit  => Recharge.Profit;
        public decimal NetProfit      => CompanyProfit - TotalExpenses;

        /// <summary>Change in the difference over the period; should match the net profit.</summary>
        public decimal DifferenceChange => ClosingDifference - OpeningDifference;
        /// <summary>Unexplained amount: difference change that profit and expenses do not account for.</summary>
        public decimal DifferenceMargin => DifferenceChange - NetProfit;
    }
}
