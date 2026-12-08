using System;
using System.Collections.Generic;
using System.Linq;

namespace VIRENDRA.Models
{
    /// <summary>Which columns a daybook groups recharges by.</summary>
    public enum DaybookMode
    {
        User,                // per user
        Vendor,              // per vendor (ApiSource)
        UserOperator,        // per user + operator
        VendorUserOperator   // per vendor + user + operator
    }

    /// <summary>
    /// One daybook row. Amounts come from Recharge; UserDebit / VendorDebit are the net
    /// debits booked against successful recharges in TxnLedger / ApiWalletTxn.
    /// </summary>
    public class DaybookRow
    {
        public int     SrNo         { get; set; }
        public int?    UserId       { get; set; }
        public string  UserName     { get; set; }
        public int?    ApiId        { get; set; }
        public string  VendorName   { get; set; }
        public int?    OpId         { get; set; }
        public string  OperatorName { get; set; }
        /// <summary>Row label in the commission report (operator, vendor, user or date).</summary>
        public string  GroupName    { get; set; }

        public int     TotalCount    { get; set; }
        public decimal TotalAmount   { get; set; }
        public int     SuccessCount  { get; set; }
        public decimal SuccessAmount { get; set; }
        public int     FailedCount   { get; set; }
        public decimal FailedAmount  { get; set; }
        public int     PendingCount  { get; set; }
        public decimal PendingAmount { get; set; }

        /// <summary>Net amount debited from users' wallets for successful recharges.</summary>
        public decimal UserDebit   { get; set; }
        /// <summary>Net amount debited from vendor wallets (after incentive) for successful recharges.</summary>
        public decimal VendorDebit { get; set; }

        /// <summary>Commission given to the user (negative = surcharge taken).</summary>
        public decimal UserComm   => SuccessAmount - UserDebit;
        /// <summary>Commission earned from the vendor.</summary>
        public decimal VendorComm => SuccessAmount - VendorDebit;
        /// <summary>Our margin: what users paid minus what vendors charged.</summary>
        public decimal Profit     => UserDebit - VendorDebit;
    }

    public class DaybookViewModel
    {
        public DaybookMode Mode  { get; set; }
        public string Title      { get; set; }
        public string ActionName { get; set; }

        public DateTime FromDate { get; set; }
        public DateTime ToDate   { get; set; }
        public int? UserId       { get; set; }
        public int? ApiId        { get; set; }
        public int? OpId         { get; set; }

        public List<LookupOption> Users     { get; set; } = new List<LookupOption>();
        public List<LookupOption> Vendors   { get; set; } = new List<LookupOption>();
        public List<LookupOption> Operators { get; set; } = new List<LookupOption>();

        public List<DaybookRow> Items { get; set; } = new List<DaybookRow>();

        public bool ShowUser     => Mode != DaybookMode.Vendor;
        public bool ShowVendor   => Mode == DaybookMode.Vendor || Mode == DaybookMode.VendorUserOperator;
        public bool ShowOperator => Mode == DaybookMode.UserOperator || Mode == DaybookMode.VendorUserOperator;

        public DaybookRow Total => new DaybookRow
        {
            TotalCount    = Items.Sum(i => i.TotalCount),
            TotalAmount   = Items.Sum(i => i.TotalAmount),
            SuccessCount  = Items.Sum(i => i.SuccessCount),
            SuccessAmount = Items.Sum(i => i.SuccessAmount),
            FailedCount   = Items.Sum(i => i.FailedCount),
            FailedAmount  = Items.Sum(i => i.FailedAmount),
            PendingCount  = Items.Sum(i => i.PendingCount),
            PendingAmount = Items.Sum(i => i.PendingAmount),
            UserDebit     = Items.Sum(i => i.UserDebit),
            VendorDebit   = Items.Sum(i => i.VendorDebit)
        };
    }

    /// <summary>Commission report: successful recharges summed by operator / vendor / user / day.</summary>
    public class CommissionReportViewModel
    {
        public static readonly string[] GroupOptions = { "operator", "vendor", "user", "date" };

        public string   GroupBy  { get; set; } = "operator";
        public DateTime FromDate { get; set; }
        public DateTime ToDate   { get; set; }
        public int? UserId       { get; set; }
        public int? ApiId        { get; set; }
        public int? OpId         { get; set; }

        public List<LookupOption> Users     { get; set; } = new List<LookupOption>();
        public List<LookupOption> Vendors   { get; set; } = new List<LookupOption>();
        public List<LookupOption> Operators { get; set; } = new List<LookupOption>();

        /// <summary>GroupName holds the operator / vendor / user / date of each row.</summary>
        public List<DaybookRow> Items { get; set; } = new List<DaybookRow>();

        public string GroupLabel =>
            GroupBy == "vendor" ? "Vendor" : GroupBy == "user" ? "User" : GroupBy == "date" ? "Date" : "Operator";

        public DaybookRow Total => new DaybookRow
        {
            SuccessCount  = Items.Sum(i => i.SuccessCount),
            SuccessAmount = Items.Sum(i => i.SuccessAmount),
            UserDebit     = Items.Sum(i => i.UserDebit),
            VendorDebit   = Items.Sum(i => i.VendorDebit)
        };
    }

    public class LookupOption
    {
        public int    Id   { get; set; }
        public string Name { get; set; }
    }
}
