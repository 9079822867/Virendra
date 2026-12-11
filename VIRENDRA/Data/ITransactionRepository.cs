using System;
using System.Collections.Generic;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    public interface ITransactionRepository
    {
        // Balances are always userId's own; allUsers = recharge figures across every user (admins)
        DashboardStats GetDashboardStats(int userId, bool allUsers = false);

        // userId null = all users (admins only)
        List<RechargeHistoryItem> GetRecentRecharges(int? userId, int top = 10);

        List<RechargeHistoryItem> GetRechargeHistory(
            int? userId, DateTime fromDate, DateTime toDate, string status, string searchText,
            int? opId = null, int? circleId = null, int? vendorId = null,
            decimal? minAmount = null, decimal? maxAmount = null);

        List<LookupItem> GetOperatorLookup();
        List<LookupItem> GetCircleLookup();

        List<RequestResponseLogItem> GetRequestResponseLogs(long recId);

        /// <summary>All RequestResponse rows in a date range (newest first, at most maxRows).</summary>
        List<RequestResponseReportItem> GetRequestResponseReport(DateTime fromDate, DateTime toDate,
            int? vendorId, int? urlTypeId, string searchText, int maxRows, int? userId = null);
        List<LookupItem> GetVendorLookup();

        /// <summary>Vendor callback hits (RequestResponse Remark CallBack / CallBack-Ignored), newest first.</summary>
        List<CallbackReportItem> GetCallbackReport(DateTime fromDate, DateTime toDate, int? vendorId,
            string result, int? statusId, string searchText, int maxRows, int? userId = null);

        /// <summary>Manual status changes: the 'Manual' log rows plus older ones found in Recharge.StatusMsg.</summary>
        List<ManualStatusReportItem> GetManualStatusReport(DateTime fromDate, DateTime toDate, int? vendorId,
            int? statusId, string searchText, int? userId = null);

        /// <summary>Every recharge still Pending (StatusId 3), oldest first.</summary>
        List<RechargeHistoryItem> GetProcessingRecharges(int? vendorId, string searchText, int? userId = null);
        List<LookupItem> GetUrlTypeLookup();

        List<TransactionHistoryItem> GetTransactionHistory(
            int? userId, DateTime fromDate, DateTime toDate, string type, string searchText);

        List<OutStandingItem> GetOutStandingReport(
            int? userId, DateTime fromDate, DateTime toDate, int? txnTypeId, int? amtTypeId, string searchText);

        decimal? GetOutStandingBalance(int userId);

        List<LookupItem> GetTxnTypes();
        List<LookupItem> GetAmtTypes();
    }
}
