using System;
using System.Collections.Generic;
using System.Linq;

namespace VIRENDRA.Models
{
    public class DashboardViewModel
    {
        public UserDashboardInfo UserInfo { get; set; }
        public WalletSummary WalletData { get; set; }
        public TransactionSummary TransactionData { get; set; }
    }

    public class UserDashboardInfo
    {
        public int UserId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string Email { get; set; }
        public string MobileNumber { get; set; }
        public decimal? CurrentBalance { get; set; }
        public decimal? OutstandingBalance { get; set; }
        public int? PackageId { get; set; }
        public string PackageName { get; set; }
    }

    // Live stats loaded from DB for the dashboard Overview tab
    public class DashboardStats
    {
        public decimal OpeningBalance  { get; set; }  // OP_Bal of first TxnLedger row today
        public decimal ClosingBalance  { get; set; }  // User.UserBal (current live balance)
        public decimal SuccessAmount   { get; set; }  // Today's success recharge amount
        public decimal FailedAmount    { get; set; }  // Today's failed recharge amount
        public decimal RefundAmount    { get; set; }  // Today's refunds (0 until refund table exists)
        public decimal CreditBalance   { get; set; }  // Today's credits from TxnLedger
        public decimal TodayEarning    { get; set; }  // Today's commission on success recharges
        public int     TotalTxnCount   { get; set; }  // Today's total recharge count
        public int     SuccessCount    { get; set; }
        public int     FailedCount     { get; set; }
        public int     PendingCount    { get; set; }
    }

    public class WalletSummary
    {
        public decimal OpeningBalance { get; set; }
        public decimal ClosingBalance { get; set; }
        public decimal TodayEarning { get; set; }
        public decimal CreditBalance { get; set; }
        public decimal RefundAmount { get; set; }
        public int TotalTransactionCount { get; set; }
    }

    public class TransactionSummary
    {
        public int SuccessCount { get; set; }
        public int FailureCount { get; set; }
        public decimal SuccessAmount { get; set; }
        public decimal FailureAmount { get; set; }
        public decimal AverageTransactionValue { get; set; }
    }

    public class RecentTransaction
    {
        public long RecId { get; set; }
        public string CustomerNo { get; set; }
        public string OperatorName { get; set; }
        public string CircleName { get; set; }
        public decimal Amount { get; set; }
        public string Status { get; set; }
        public DateTime RequestTime { get; set; }
        public string UserTxnId { get; set; }
        public decimal? Commission { get; set; }
    }

    public class ApiKeySettingsViewModel
    {
        public int UserId { get; set; }
        public string Username { get; set; }
        public string IpAddress { get; set; }
        public string Token { get; set; }
        public string CallbackUrl { get; set; }
        public bool IsVerified { get; set; }
    }

    public class OperatorwiseReportViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public int? UserId { get; set; }
        public int? ApiId { get; set; }
        public int? OpId { get; set; }
        public decimal? MinAmount { get; set; }
        public decimal? MaxAmount { get; set; }
        public bool OwnOnly { get; set; }          // MyReports: the user's own recharges (no user / vendor filters)
        public List<LookupOption> Users { get; set; } = new List<LookupOption>();
        public List<LookupOption> Vendors { get; set; } = new List<LookupOption>();
        public List<LookupOption> Operators { get; set; } = new List<LookupOption>();
        public List<OperatorwiseReportItem> Items { get; set; } = new List<OperatorwiseReportItem>();
        public OperatorwiseReportItem Total { get; set; } = new OperatorwiseReportItem();
    }

    // One operator's recharges in the range, split by status.
    // Failed includes Refund (4); Processing = Pending (3); Hold = 5.
    // Commission / Surcharge are counted on successful recharges only.
    public class OperatorwiseReportItem
    {
        public int SrNo { get; set; }
        public string Operator { get; set; }
        public int Count { get; set; }
        public decimal Amount { get; set; }
        public int SuccessCount { get; set; }
        public decimal SuccessAmount { get; set; }
        public int FailedCount { get; set; }
        public decimal FailedAmount { get; set; }
        public int ProcessingCount { get; set; }
        public decimal ProcessingAmount { get; set; }
        public int HoldCount { get; set; }
        public decimal HoldAmount { get; set; }
        public decimal Commission { get; set; }
        public decimal Surcharge { get; set; }
    }

    public class RechargeHistoryViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string Status { get; set; }
        public string SearchText { get; set; }
        public int? OpId { get; set; }
        public int? CircleId { get; set; }
        public int? VendorId { get; set; }             // admins only
        public decimal? MinAmount { get; set; }        // amount-wise filter
        public decimal? MaxAmount { get; set; }
        public List<LookupItem> Operators { get; set; } = new List<LookupItem>();
        public List<LookupItem> Circles { get; set; } = new List<LookupItem>();
        public List<LookupItem> Vendors { get; set; } = new List<LookupItem>();
        public List<RechargeHistoryItem> Items { get; set; }
        public int TotalCount { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal TotalCommission { get; set; }
        public int SuccessCount { get; set; }
        public decimal SuccessAmount { get; set; }
        public int FailedCount { get; set; }
        public int PendingCount { get; set; }
    }

    public class RechargeHistoryItem
    {
        public int SrNo { get; set; }
        public long RecId { get; set; }            // Recharge.Id
        public int StatusId { get; set; }          // Recharge.StatusId
        public bool HasComplaint { get; set; }     // a Complaint row exists for this recharge
        public string TxnId { get; set; }         // Recharge.TxnId (kept for the mobile app)
        public string UserTxnId { get; set; }     // client's own txn ID (APP… / API user's ref)
        public string OurRefTxnId { get; set; }   // Internal reference ID
        public string ApiTxnId { get; set; }       // API-side (vendor) transaction ID
        public string OptTxnId { get; set; }       // operator reference ID
        public string Number { get; set; }         // CustomerNo
        public string Operator { get; set; }
        public string CircleName { get; set; }
        public string VendorName { get; set; }     // ApiSource.ApiName — shown to SuperAdmin/Admin only
        public string UserName { get; set; }       // UserProfile.FullName, else Username
        public string UserMobile { get; set; }     // UserProfile.MobileNumber, else a numeric Username
        public decimal Amount { get; set; }
        public decimal Commission { get; set; }
        public string Status { get; set; }         // Success | Failed | Pending
        public string StatusMsg { get; set; }      // Raw message from API
        public DateTime Date { get; set; }
    }

    // One RequestResponse row for a recharge — shown to SuperAdmin/Admin from Recharge History
    public class RequestResponseLogItem
    {
        public long Id { get; set; }
        public string UrlType { get; set; }        // ApiUrlType.TypeName (RechargeRequest, Callback, ...)
        public string VendorName { get; set; }     // ApiSource.ApiName
        public string RefId { get; set; }
        public string Remark { get; set; }
        public string RequestTxt { get; set; }
        public string ResponseText { get; set; }
        public DateTime? AddedDate { get; set; }
    }

    // One row of the Request/Response Log report (all RequestResponse rows in a date range)
    public class RequestResponseReportItem
    {
        public long Id { get; set; }
        public long? RecId { get; set; }
        public string UserName { get; set; }       // Username of the recharge owner
        public string CustomerNo { get; set; }
        public string UserTxnId { get; set; }
        public string UrlType { get; set; }        // ApiUrlType.TypeName
        public string VendorName { get; set; }     // ApiSource.ApiName
        public string RefId { get; set; }
        public string Remark { get; set; }
        public string RequestTxt { get; set; }
        public string ResponseText { get; set; }
        public DateTime? AddedDate { get; set; }
    }

    public class RequestResponseReportViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public int? VendorId { get; set; }
        public int? UrlTypeId { get; set; }
        public string SearchText { get; set; }
        public int MaxRows { get; set; }
        public List<RequestResponseReportItem> Items { get; set; } = new List<RequestResponseReportItem>();
    }

    // One vendor callback hit (RequestResponse rows with Remark 'CallBack' / 'CallBack-Ignored')
    public class CallbackReportItem
    {
        public long Id { get; set; }
        public long? RecId { get; set; }
        public DateTime? AddedDate { get; set; }
        public string Remark { get; set; }          // CallBack = applied, CallBack-Ignored = not applied
        public string RefId { get; set; }
        public string UserName { get; set; }
        public string CustomerNo { get; set; }
        public string UserTxnId { get; set; }
        public string VendorName { get; set; }
        public string Operator { get; set; }
        public decimal? Amount { get; set; }
        public int? StatusId { get; set; }          // recharge's status now
        public string RawText { get; set; }         // what the vendor sent
        public string DecisionLog { get; set; }     // what we did with it
        public bool Applied => string.Equals(Remark, "CallBack", StringComparison.OrdinalIgnoreCase);
    }

    public class CallbackReportViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public int? VendorId { get; set; }
        public string Result { get; set; }          // "", applied, ignored
        public int? StatusId { get; set; }
        public string SearchText { get; set; }
        public int MaxRows { get; set; }
        public List<CallbackReportItem> Items { get; set; } = new List<CallbackReportItem>();
    }

    // One manual status change. Source "Log" = RequestResponse row (Remark 'Manual');
    // "Status msg" = older change found only in Recharge.StatusMsg (before the log existed).
    public class ManualStatusReportItem
    {
        public string Source { get; set; }
        public DateTime? ChangedAt { get; set; }
        public long RecId { get; set; }
        public string UserName { get; set; }
        public string CustomerNo { get; set; }
        public string Operator { get; set; }
        public string VendorName { get; set; }
        public decimal Amount { get; set; }
        public int StatusId { get; set; }           // recharge's status now
        public string Change { get; set; }          // e.g. "Hold → Success"
        public string ChangedBy { get; set; }
        public string Note { get; set; }
    }

    public class ManualStatusReportViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public int? VendorId { get; set; }
        public int? StatusId { get; set; }
        public string SearchText { get; set; }
        public List<ManualStatusReportItem> Items { get; set; } = new List<ManualStatusReportItem>();
        public int SuccessCount => Items.Count(i => i.StatusId == 1);
        public int FailedCount => Items.Count(i => i.StatusId == 2 || i.StatusId == 4);
        public decimal SuccessAmount => Items.Where(i => i.StatusId == 1).Sum(i => i.Amount);
        public decimal FailedAmount => Items.Where(i => i.StatusId == 2 || i.StatusId == 4).Sum(i => i.Amount);
    }

    public class TransactionHistoryViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string Type { get; set; }
        public string SearchText { get; set; }
        public List<TransactionHistoryItem> Items { get; set; }
        public int TotalCount { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal TotalDebit { get; set; }
    }

    public class TransactionHistoryItem
    {
        public int SrNo { get; set; }
        public string TxnId { get; set; }
        public string Type { get; set; }
        public string Description { get; set; }
        public decimal Credit { get; set; }
        public decimal Debit { get; set; }
        public decimal Balance { get; set; }
        public string UserName { get; set; }
        public string UserMobile { get; set; }
        public DateTime Date { get; set; }
    }

    // Outstanding (credit) ledger: TxnLedgerCredit, written by sp_AddUserWallet
    public class OutStandingReportViewModel
    {
        public DateTime FromDate   { get; set; }
        public DateTime ToDate     { get; set; }
        public int?     UserId     { get; set; }
        public int?     TxnTypeId  { get; set; }
        public int?     AmtTypeId  { get; set; }
        public string   SearchText { get; set; }
        public bool     IsAdmin    { get; set; }

        /// <summary>Current User.UserOutStandingBal — only when one user is selected / scoped.</summary>
        public decimal? CurrentOutstanding { get; set; }

        public List<OutStandingItem> Items { get; set; } = new List<OutStandingItem>();
        public int     TotalCount  { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal TotalDebit  { get; set; }
    }

    public class OutStandingItem
    {
        public long     Id          { get; set; }
        public string   UserName    { get; set; }
        public string   RefTxnId    { get; set; }
        public decimal  OpeningBal  { get; set; }
        public decimal  Credit      { get; set; }
        public decimal  Debit       { get; set; }
        public decimal  ClosingBal  { get; set; }
        public string   AmtType     { get; set; }
        public string   TxnType     { get; set; }
        public DateTime TxnDate     { get; set; }
        public string   Remark      { get; set; }
    }

    public class LookupItem
    {
        public int    Id   { get; set; }
        public string Name { get; set; }
    }

    public class RechargeRequestModel
    {
        [System.ComponentModel.DataAnnotations.Required]
        public int OperatorId { get; set; }

        public int CircleId { get; set; }

        [System.ComponentModel.DataAnnotations.Required]
        public string CustomerNo { get; set; }

        [System.ComponentModel.DataAnnotations.Required]
        [System.ComponentModel.DataAnnotations.Range(1, 100000)]
        public decimal Amount { get; set; }

        public byte RCTypeId { get; set; } = 1;

        public string UserTxnId { get; set; }
    }

    public class RechargeFormViewModel
    {
        public RechargeRequestModel Request { get; set; } = new RechargeRequestModel();
        public System.Web.Mvc.SelectList OperatorList { get; set; }
        public System.Web.Mvc.SelectList CircleList { get; set; }
        public List<RechargeHistoryItem> RecentRecharges { get; set; } = new List<RechargeHistoryItem>();
        public RechargeResult Result { get; set; }

        // Full lists for the Paytm-style tabbed picker (Prepaid / Postpaid / DTH)
        public List<Operator> Operators { get; set; } = new List<Operator>();
        public List<Circle>   Circles   { get; set; } = new List<Circle>();

        // OperatorType IDs
        public const int TYPE_PREPAID  = 1;
        public const int TYPE_POSTPAID = 2;
        public const int TYPE_DTH      = 3;
    }

    /// <summary>One recharge as shown on the Recharge/Receipt page.</summary>
    public class RechargeReceipt
    {
        public long     RecId        { get; set; }
        public int      UserId       { get; set; }
        public string   UserTxnId    { get; set; }
        public string   OurRefTxnId  { get; set; }
        public string   ApiTxnId     { get; set; }
        public string   OptTxnId     { get; set; }    // operator's reference
        public string   CustomerNo   { get; set; }
        public string   Operator     { get; set; }
        public string   OperatorType { get; set; }    // Prepaid / Postpaid / DTH
        public string   Circle       { get; set; }
        public decimal  Amount       { get; set; }
        public decimal  Commission   { get; set; }
        public int      StatusId     { get; set; }
        public DateTime RequestTime  { get; set; }
        public DateTime? ResponseTime { get; set; }
        public decimal? BalanceAfter { get; set; }    // Recharge.UserBal

        public string Status => StatusId == 1 ? "Success" : StatusId == 2 || StatusId == 4 ? "Failed" : "Pending";

        // Friendly message from the service right after submit (not stored in the table)
        public string Message { get; set; }
    }

    public class RechargeResult
    {
        public bool   Success    { get; set; }
        public bool   IsPending  { get; set; }
        public string Status     { get; set; }   // "Success" | "Pending" | "Failed"
        public string Message    { get; set; }
        public string ApiTxnId   { get; set; }
        public long   RecId      { get; set; }
        public string UserTxnId  { get; set; }
        public string OperatorRef { get; set; }   // operator's reference (vendor reply)
        public decimal DebitAmount { get; set; }  // amount taken from the wallet
    }
}
