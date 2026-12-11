using System;
using System.Linq;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;
using VIRENDRA.Services;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer, RoleConstants.Support)]
    public class TransactionController : Controller
    {
        private readonly ITransactionRepository _txnRepo;
        private readonly IRechargeRepository    _rechargeRepo;
        private readonly IComplaintRepository   _complaintRepo;
        private readonly ComplaintService       _complaintSvc;
        private readonly IUserRepository        _userRepo;
        private readonly StatusCheckService     _statusSvc;

        public TransactionController(ITransactionRepository txnRepo, IRechargeRepository rechargeRepo,
            IComplaintRepository complaintRepo, ComplaintService complaintSvc, IUserRepository userRepo,
            StatusCheckService statusSvc)
        {
            _txnRepo       = txnRepo;
            _rechargeRepo  = rechargeRepo;
            _complaintRepo = complaintRepo;
            _complaintSvc  = complaintSvc;
            _userRepo      = userRepo;
            _statusSvc     = statusSvc;
        }

        // Processing (Pending) recharges with a vendor Status Check — SuperAdmin / Admin only.
        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult ProcessingReport(int? vendorId, string searchText, int? userId,
                                             decimal? minAmount, decimal? maxAmount, string export)
        {
            int? vId = vendorId > 0 ? vendorId : null;
            ViewBag.VendorList = _txnRepo.GetVendorLookup()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == vId }).ToList();
            ViewBag.VendorId   = vId;
            ViewBag.SearchText = searchText;
            decimal? minAmt = minAmount > 0 ? minAmount : null;
            decimal? maxAmt = maxAmount > 0 ? maxAmount : null;
            ViewBag.MinAmount = minAmt;
            ViewBag.MaxAmount = maxAmt;

            var rows = new System.Collections.Generic.List<RechargeHistoryItem>();
            int? uFilter = UserFilter(userId);
            try { rows = _txnRepo.GetProcessingRecharges(vId, searchText, uFilter); }
            catch (Exception ex) { TempData["ErrorMessage"] = "Failed to load: " + ex.GetBaseException().Message; }

            if (minAmt.HasValue) rows = rows.Where(r => r.Amount >= minAmt.Value).ToList();
            if (maxAmt.HasValue) rows = rows.Where(r => r.Amount <= maxAmt.Value).ToList();

            if (export == "xlsx")
                return ExportRecharges("ProcessingReport_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm"), "Processing", rows, true);

            return View(rows);
        }

        // "Export to Excel" for Recharge History / Processing: same rows the page shows.
        // Vendor columns only for admins (the caller has already blanked them for others).
        private ActionResult ExportRecharges(string fileName, string sheet,
            System.Collections.Generic.List<RechargeHistoryItem> rows, bool isAdmin)
        {
            var headers = new System.Collections.Generic.List<string>
                { "Sr", "Date", "Rec Id", "Txn Id", "User Txn Id", "Number", "Operator", "Circle", "Amount", "Commission", "Status", "Operator Ref", "Message" };
            if (isAdmin) headers.InsertRange(2, new[] { "User", "User Mobile", "Vendor", "Vendor Txn Id" });

            int i = 0;
            var data = rows.Select(r =>
            {
                var cells = new System.Collections.Generic.List<object>
                    { ++i, r.Date, r.RecId, r.OurRefTxnId ?? r.TxnId, r.UserTxnId, r.Number, r.Operator, r.CircleName,
                      r.Amount, r.Commission, r.Status, r.OptTxnId, r.StatusMsg };
                if (isAdmin) cells.InsertRange(2, new object[] { r.UserName, r.UserMobile, r.VendorName, r.ApiTxnId });
                return cells.ToArray();
            });
            return XlsxWriter.File(fileName, sheet, headers, data);
        }

        // One recharge per call; the page loops over the ticked rows.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public JsonResult StatusCheck(long recId)
        {
            try
            {
                string by = (Session["Username"] ?? "admin").ToString();
                var r = _statusSvc.Check(recId, by);
                return Json(new { ok = r.Ok, changed = r.Changed, status = r.Status, message = r.Message });
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/StatusCheck");
                return Json(new { ok = false, changed = false, status = "Pending", message = ex.GetBaseException().Message });
            }
        }

        [HttpGet]
        public ActionResult Index()
        {
            return RedirectToAction("RechargeHistory");
        }

        [HttpGet]
        public ActionResult RechargeHistory(DateTime? fromDate, DateTime? toDate, string status, string searchText, int? userId,
                                            int? opId, int? circleId, int? vendorId,
                                            decimal? minAmount, decimal? maxAmount, string export)
        {
            DateTime from = fromDate ?? DateTime.Today;
            DateTime to   = toDate   ?? DateTime.Today;

            bool isAdmin = IsAdmin();
            int? op  = opId     > 0 ? opId     : null;
            int? cir = circleId > 0 ? circleId : null;
            int? ven = isAdmin && vendorId > 0 ? vendorId : null;   // vendor filter is admin-only
            decimal? minAmt = minAmount > 0 ? minAmount : null;
            decimal? maxAmt = maxAmount > 0 ? maxAmount : null;
            if (minAmt.HasValue && maxAmt.HasValue && maxAmt < minAmt) { var t = minAmt; minAmt = maxAmt; maxAmt = t; }

            // Non-admin roles see only their own transactions; admins may pick one user
            var rows = _txnRepo.GetRechargeHistory(UserFilter(userId), from, to, status, searchText, op, cir, ven, minAmt, maxAmt);

            ViewBag.CanChangeStatus = isAdmin;

            // Vendor (API source) names and vendor txn IDs are internal: only SuperAdmin/Admin may see them
            ViewBag.ShowVendor = isAdmin;
            ViewBag.ShowUser   = isAdmin;   // whose recharge — admins see every user
            if (!isAdmin)
                rows.ForEach(r => { r.VendorName = null; r.ApiTxnId = null; });

            if (export == "xlsx")
                return ExportRecharges("RechargeReport_" + from.ToString("yyyy-MM-dd") + "_to_" + to.ToString("yyyy-MM-dd"),
                                       "Recharge Report", rows, isAdmin);

            var model = new RechargeHistoryViewModel
            {
                FromDate        = from,
                ToDate          = to,
                Status          = status,
                SearchText      = searchText,
                OpId            = op,
                CircleId        = cir,
                VendorId        = ven,
                MinAmount       = minAmt,
                MaxAmount       = maxAmt,
                Operators       = _txnRepo.GetOperatorLookup(),
                Circles         = _txnRepo.GetCircleLookup(),
                Vendors         = isAdmin ? _txnRepo.GetVendorLookup() : new System.Collections.Generic.List<LookupItem>(),
                Items           = rows,
                TotalCount      = rows.Count,
                TotalAmount     = rows.Sum(r => r.Amount),
                TotalCommission = rows.Sum(r => r.Commission),
                SuccessCount    = rows.Count(r => r.StatusId == RechargeStatusCodes.SUCCESS),
                SuccessAmount   = rows.Where(r => r.StatusId == RechargeStatusCodes.SUCCESS).Sum(r => r.Amount),
                FailedCount     = rows.Count(r => r.StatusId == RechargeStatusCodes.FAILED),
                PendingCount    = rows.Count(r => r.StatusId != RechargeStatusCodes.SUCCESS && r.StatusId != RechargeStatusCodes.FAILED)
            };

            return View(model);
        }

        [HttpGet]
        public ActionResult TransactionHistory(DateTime? fromDate, DateTime? toDate, string type, string searchText, int? userId)
        {
            DateTime from = fromDate ?? DateTime.Today;
            DateTime to   = toDate   ?? DateTime.Today;

            var rows = _txnRepo.GetTransactionHistory(UserFilter(userId), from, to, type, searchText);
            ViewBag.ShowUser = IsAdmin();   // whose entry — admins see every user

            var model = new TransactionHistoryViewModel
            {
                FromDate    = from,
                ToDate      = to,
                Type        = type,
                SearchText  = searchText,
                Items       = rows,
                TotalCount  = rows.Count,
                TotalCredit = rows.Sum(r => r.Credit),
                TotalDebit  = rows.Sum(r => r.Debit)
            };

            return View(model);
        }

        // Client change #12: transaction-wise ledger — one row per transaction with
        // Opening, Debit, Commission, Credit and Closing. Non-admins see only their own.
        [HttpGet]
        public ActionResult TxnLedger(DateTime? fromDate, DateTime? toDate, int? userId, string searchText, string export)
        {
            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate   ?? DateTime.Today).Date;
            if (to < from) { var t = from; from = to; to = t; }

            bool isAdmin = IsAdmin();
            int? uId = UserFilter(userId);
            var model = new TxnWiseLedgerViewModel
            {
                Mode = "user", FromDate = from, ToDate = to, SearchText = searchText, ShowParty = isAdmin
            };
            try { model.Items = new TxnWiseLedgerRepository().GetUserLedger(uId, from, to, searchText); }
            catch (Exception ex) { TempData["ErrorMessage"] = "Failed to load: " + ex.GetBaseException().Message; }

            if (export == "xlsx")
                return TxnLedgerExport("UserLedger_" + from.ToString("yyyy-MM-dd") + "_to_" + to.ToString("yyyy-MM-dd"), "User", model);
            return View("TxnLedger", model);
        }

        /// <summary>Excel download of a transaction-wise ledger (user or vendor).</summary>
        public static ActionResult TxnLedgerExport(string fileName, string partyLabel, TxnWiseLedgerViewModel m)
        {
            var headers = new System.Collections.Generic.List<string>
                { "Date", "Rec Id", "Ref / Txn Id", "Number", "Operator", "Recharge Amount", "Status",
                  "Opening", "Debit", "Commission", "Credit", "Closing", "Remark" };
            if (m.ShowParty) headers.Insert(1, partyLabel);
            var rows = m.Items.Select(r =>
            {
                var cells = new System.Collections.Generic.List<object>
                    { r.Date, r.RecId, r.RefTxnId, r.Number, r.Operator, r.RechargeAmount, r.Status,
                      r.Opening, r.Debit, r.Commission, r.Credit, r.Closing, r.Remark };
                if (m.ShowParty) cells.Insert(1, r.PartyName);
                return cells.ToArray();
            });
            return XlsxWriter.File(fileName, partyLabel + " Ledger", headers, rows);
        }

        // Outstanding (credit) ledger — TxnLedgerCredit. Admins see everyone (or pick a user);
        // other roles only their own rows.
        [HttpGet]
        public ActionResult OutStandingReport(DateTime? fromDate, DateTime? toDate, int? userId,
            int? txnTypeId, int? amtTypeId, string searchText)
        {
            DateTime from = fromDate ?? DateTime.Today;
            DateTime to   = toDate   ?? DateTime.Today;
            if (to < from) { var t = from; from = to; to = t; }

            bool isAdmin   = IsAdmin();
            int? filterId  = UserFilter(userId);

            var rows = _txnRepo.GetOutStandingReport(filterId, from, to,
                txnTypeId > 0 ? txnTypeId : null, amtTypeId > 0 ? amtTypeId : null, searchText);

            ViewBag.TxnTypeList = _txnRepo.GetTxnTypes()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == txnTypeId }).ToList();
            ViewBag.AmtTypeList = _txnRepo.GetAmtTypes()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == amtTypeId }).ToList();

            var model = new OutStandingReportViewModel
            {
                FromDate           = from,
                ToDate             = to,
                UserId             = filterId,
                TxnTypeId          = txnTypeId,
                AmtTypeId          = amtTypeId,
                SearchText         = searchText,
                IsAdmin            = isAdmin,
                CurrentOutstanding = filterId.HasValue ? _txnRepo.GetOutStandingBalance(filterId.Value) : null,
                Items              = rows,
                TotalCount         = rows.Count,
                TotalCredit        = rows.Sum(r => r.Credit),
                TotalDebit         = rows.Sum(r => r.Debit)
            };

            return View(model);
        }

        // Manual status change from Recharge History — SuperAdmin / Admin only.
        // usp_UpdateRechargeStatus applies the ledger side (refund on Failed, commission on Success).
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult ChangeStatus(long recId, int statusId, string apiTxnId, string statusMsg, string returnUrl)
        {
            ActionResult back = Url.IsLocalUrl(returnUrl)
                ? (ActionResult)Redirect(returnUrl)
                : RedirectToAction("RechargeHistory");

            var r = ApplyManualStatus(recId, statusId, apiTxnId, null, statusMsg);
            TempData[r.Ok ? "SuccessMessage" : "ErrorMessage"] = r.Message;
            return back;
        }

        // Manual / bulk status change from the Processing page — one recharge per call (the page loops).
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public JsonResult ManualStatus(long recId, int statusId, string apiTxnId, string optTxnId, string statusMsg)
        {
            if (statusId != RechargeStatusCodes.SUCCESS && statusId != RechargeStatusCodes.FAILED)
                return Json(new { ok = false, status = "Pending", message = "Choose Success or Failed." });

            var r = ApplyManualStatus(recId, statusId, apiTxnId, optTxnId, statusMsg);
            int now = (r.Ok ? statusId : (_rechargeRepo.GetRechargeStatusId(recId) ?? RechargeStatusCodes.PENDING));
            return Json(new { ok = r.Ok, status = StatusName(now), message = r.Message });
        }

        // Shared rules for every manual change. usp_UpdateRechargeStatus applies the ledger side
        // (refund on Failed, commission on Success); API users get their webhook on a final status.
        private (bool Ok, string Message) ApplyManualStatus(long recId, int statusId,
            string apiTxnId, string optTxnId, string statusMsg)
        {
            if (statusId != RechargeStatusCodes.SUCCESS &&
                statusId != RechargeStatusCodes.PENDING &&
                statusId != RechargeStatusCodes.FAILED)
                return (false, "Invalid status selected.");

            int? current = _rechargeRepo.GetRechargeStatusId(recId);
            if (current == null)       return (false, "Recharge #" + recId + " not found.");
            if (current == statusId)   return (false, "Recharge #" + recId + " is already " + StatusName(statusId) + ".");
            if (current == RechargeStatusCodes.FAILED)
                // Failed recharges are already refunded; changing them would need a fresh debit
                return (false, "Recharge #" + recId + " is Failed (refunded) and cannot be changed.");

            try
            {
                string by = (Session["Username"] ?? "admin").ToString();
                string msg = string.IsNullOrWhiteSpace(statusMsg)
                    ? "Manual status change by " + by
                    : statusMsg.Trim() + " (by " + by + ")";
                if (msg.Length > 200) msg = msg.Substring(0, 200);

                _rechargeRepo.UpdateRechargeStatus(recId, 0, statusId,
                    apiTxnId?.Trim(), optTxnId?.Trim(), msg, "Manual-" + by,
                    out bool isDownline, out bool isRefund, out string spLog);

                // Audit row for the Manual Status report (who, old → new, message). Best-effort.
                try
                {
                    var rc0 = _rechargeRepo.GetStatusCheckTarget(recId);
                    _rechargeRepo.InsertReqRes(rc0?.UserId ?? 0, 0, recId, by, "Manual",
                        AnyStatusName(current.Value) + " -> " + AnyStatusName(statusId),
                        msg + (isRefund ? " | refunded" : "") + (string.IsNullOrEmpty(spLog) ? "" : " | SP: " + spLog),
                        rc0?.CustomerNo, rc0?.UserTxnId);
                }
                catch (Exception logEx) { ErrorLogger.Log(logEx, ErrorLogger.Web, "Transaction/ApplyManualStatus-log"); }

                if (statusId != RechargeStatusCodes.PENDING)
                {
                    try
                    {
                        var rc = _rechargeRepo.GetStatusCheckTarget(recId);
                        if (rc != null)
                            CallbackController.QueueUserCallback(rc, statusId,
                                string.IsNullOrWhiteSpace(optTxnId) ? rc.OptTxnId : optTxnId.Trim(), msg);
                    }
                    catch { /* webhook is best-effort */ }
                }

                return (true, "Recharge #" + recId + " updated to " + StatusName(statusId) +
                    (statusId == RechargeStatusCodes.FAILED ? (isRefund ? ". Amount refunded." : ". Refund not reported by SP.") : "."));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/ApplyManualStatus");
                return (false, "Recharge #" + recId + ": status update failed: " + ex.GetBaseException().Message);
            }
        }

        // Raw vendor request/response log (RequestResponse table) for one recharge — SuperAdmin / Admin only.
        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult RequestResponseLog(long recId)
        {
            try
            {
                var rows = _txnRepo.GetRequestResponseLogs(recId).Select(r => new
                {
                    r.Id,
                    r.UrlType,
                    r.VendorName,
                    r.RefId,
                    r.Remark,
                    r.RequestTxt,
                    r.ResponseText,
                    AddedDate = r.AddedDate?.ToString("dd MMM yyyy hh:mm:ss tt")
                });
                return Json(new { ok = true, rows }, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/RequestResponseLog");
                return Json(new { ok = false, message = ex.GetBaseException().Message }, JsonRequestBehavior.AllowGet);
            }
        }

        // Request/Response log report: every vendor call (RequestResponse table) in a date range — SuperAdmin / Admin only.
        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult RequestResponseReport(DateTime? fromDate, DateTime? toDate, int? vendorId,
            int? urlTypeId, string searchText, int? userId)
        {
            const int maxRows = 500;   // request/response text is large: cap the page

            DateTime from = fromDate ?? DateTime.Today;
            DateTime to   = toDate   ?? DateTime.Today;
            if (to < from) { var t = from; from = to; to = t; }

            int? vId = vendorId  > 0 ? vendorId  : null;
            int? uId = urlTypeId > 0 ? urlTypeId : null;

            ViewBag.VendorList = _txnRepo.GetVendorLookup()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == vId }).ToList();
            ViewBag.UrlTypeList = _txnRepo.GetUrlTypeLookup()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == uId }).ToList();

            var model = new RequestResponseReportViewModel
            {
                FromDate   = from,
                ToDate     = to,
                VendorId   = vId,
                UrlTypeId  = uId,
                SearchText = searchText,
                MaxRows    = maxRows
            };

            try
            {
                model.Items = _txnRepo.GetRequestResponseReport(from, to, vId, uId, searchText, maxRows, UserFilter(userId));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/RequestResponseReport");
                TempData["ErrorMessage"] = "Failed to load log: " + ex.GetBaseException().Message;
            }

            return View(model);
        }

        // Vendor callback report: every callback a vendor sent us (applied or ignored) — SuperAdmin / Admin only.
        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult CallbackReport(DateTime? fromDate, DateTime? toDate, int? vendorId,
            string result, int? statusId, string searchText, int? userId)
        {
            const int maxRows = 500;

            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate   ?? DateTime.Today).Date;
            if (to < from) { var t = from; from = to; to = t; }

            int? vId = vendorId > 0 ? vendorId : null;
            int? sId = statusId > 0 ? statusId : null;

            ViewBag.VendorList = _txnRepo.GetVendorLookup()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == vId }).ToList();

            var model = new CallbackReportViewModel
            {
                FromDate = from, ToDate = to, VendorId = vId, Result = result,
                StatusId = sId, SearchText = searchText, MaxRows = maxRows
            };

            try
            {
                model.Items = _txnRepo.GetCallbackReport(from, to, vId, result, sId, searchText, maxRows, UserFilter(userId));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/CallbackReport");
                TempData["ErrorMessage"] = "Failed to load callbacks: " + ex.GetBaseException().Message;
            }

            return View(model);
        }

        // Manual status report: every recharge whose status an admin changed by hand — SuperAdmin / Admin only.
        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult ManualStatusReport(DateTime? fromDate, DateTime? toDate, int? vendorId,
            int? statusId, string searchText, int? userId)
        {
            DateTime from = (fromDate ?? DateTime.Today.AddDays(-6)).Date;
            DateTime to   = (toDate   ?? DateTime.Today).Date;
            if (to < from) { var t = from; from = to; to = t; }

            int? vId = vendorId > 0 ? vendorId : null;
            int? sId = statusId > 0 ? statusId : null;

            ViewBag.VendorList = _txnRepo.GetVendorLookup()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == vId }).ToList();

            var model = new ManualStatusReportViewModel
            {
                FromDate = from, ToDate = to, VendorId = vId, StatusId = sId, SearchText = searchText
            };

            try
            {
                model.Items = _txnRepo.GetManualStatusReport(from, to, vId, sId, searchText, UserFilter(userId));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/ManualStatusReport");
                TempData["ErrorMessage"] = "Failed to load report: " + ex.GetBaseException().Message;
            }

            return View(model);
        }

        [NonAction]
        public static string AnyStatusName(int statusId)
        {
            switch (statusId)
            {
                case 1: return "Success";
                case 2: return "Failed";
                case 3: return "Processing";
                case 4: return "Refund";
                case 5: return "Hold";
                default: return "Status " + statusId;
            }
        }

        private static string StatusName(int statusId)
            => statusId == RechargeStatusCodes.SUCCESS ? "Success"
             : statusId == RechargeStatusCodes.FAILED  ? "Failed"
             : "Pending";

        private bool IsAdmin()
        {
            byte roleId = (byte)(Session["RoleId"] ?? (byte)0);
            return roleId == RoleConstants.SuperAdmin || roleId == RoleConstants.Admin;
        }

        // ── Complaints (disputes) ────────────────────────────────────────────

        // Book a complaint from Recharge History. Non-admins only on their own recharges.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CreateComplaint(long recId, string remark, string returnUrl)
        {
            ActionResult back = Url.IsLocalUrl(returnUrl)
                ? (ActionResult)Redirect(returnUrl)
                : RedirectToAction("RechargeHistory");

            try
            {
                int userId = (int)Session["UserId"];
                var result = _complaintSvc.Book(recId.ToString(), remark, userId, IsAdmin() ? (int?)null : userId);

                if (result.Status == ComplaintBookStatus.Booked)
                    TempData["SuccessMessage"] = "Complaint #" + result.ComplaintId + " booked for recharge #" + recId + ".";
                else
                    TempData["ErrorMessage"] = result.Message;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/CreateComplaint");
                TempData["ErrorMessage"] = "Complaint failed: " + ex.GetBaseException().Message;
            }

            return back;
        }

        // Dispute / complaint report. Admins see every user's complaints; others only their own.
        [HttpGet]
        public ActionResult ComplaintReport(DateTime? fromDate, DateTime? toDate, int? statusId, string searchText, int? userId)
        {
            DateTime to   = toDate   ?? DateTime.Today;
            DateTime from = fromDate ?? to.AddDays(-30);

            var model = new ComplaintReportViewModel
            {
                FromDate   = from,
                ToDate     = to,
                StatusId   = statusId,
                SearchText = searchText,
                IsAdmin    = IsAdmin(),
                Items      = _complaintRepo.GetComplaintReport(UserFilter(userId), from, to, statusId, searchText)
            };

            return View(model);
        }

        // Admin: resolve (or keep processing) with an optional refund of the recharge.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult ResolveComplaint(long complaintId, bool isResolved, bool isRefund, string comment, string returnUrl)
        {
            ActionResult back = Url.IsLocalUrl(returnUrl)
                ? (ActionResult)Redirect(returnUrl)
                : RedirectToAction("ComplaintReport");

            try
            {
                int    adminId   = (int)Session["UserId"];
                string adminName = (Session["Username"] ?? "admin").ToString();

                var (ok, message) = _complaintSvc.Resolve(complaintId, isResolved, isRefund, comment, adminId, adminName);
                TempData[ok ? "SuccessMessage" : "ErrorMessage"] = message;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Transaction/ResolveComplaint");
                TempData["ErrorMessage"] = "Complaint update failed: " + ex.GetBaseException().Message;
            }

            return back;
        }

        [HttpGet]
        public ActionResult Details()
        {
            return RedirectToAction("TransactionHistory");
        }

        // Report user filter: admins get ViewBag.UserList ("Name - Company - Id") and may pick one user
        // (none = all users); every other role is always fixed to its own records.
        private int? UserFilter(int? userId)
        {
            if (!IsAdmin()) return GetScopedUserId();

            int? id = userId > 0 ? userId : null;
            ViewBag.UserId   = id;
            ViewBag.UserList = UserDisplay.GetUsers()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == id })
                .ToList();
            return id;
        }

        // SuperAdmin and Admin see all users; others see only their own records
        private int? GetScopedUserId()
        {
            byte roleId = (byte)(Session["RoleId"] ?? (byte)0);
            if (roleId == RoleConstants.SuperAdmin || roleId == RoleConstants.Admin)
                return null;

            return (int?)Session["UserId"];
        }
    }
}
