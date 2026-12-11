using System;
using System.Linq;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    // Add Money credits / debits a user's wallet directly (sp_AddUserWallet), so the whole
    // controller is SuperAdmin / Admin only.
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.Support)]
    public class WalletController : Controller
    {
        private readonly IWalletRepository _walletRepo;
        private readonly IUserRepository   _userRepo;

        public WalletController(IWalletRepository walletRepo, IUserRepository userRepo)
        {
            _walletRepo = walletRepo;
            _userRepo   = userRepo;
        }

        // ─── Shared helpers ────────────────────────────────────────────────────

        private void PopulateDropdowns(int? selectedUserId = null,
                                       int? selectedBankId = null,
                                       string selectedTransferType = "IMPS",
                                       string selectedWalletType   = "Main")
        {
            ViewBag.UserList = new SelectList(
                UserDisplay.GetUsers(), "Id", "Name", selectedUserId);

            ViewBag.BankAccountList = new SelectList(
                _walletRepo.GetAllBankAccounts(), "Id", "HolderName", selectedBankId);

            // Payment modes come from the TransferType table (now includes CREDIT and FUND TRANSFER)
            var modes = _walletRepo.GetTransferTypes();
            ViewBag.TransferTypeList = modes.Any()
                ? new SelectList(modes.Select(t => new { Value = t.Name, Text = t.Name }), "Value", "Text",
                      modes.FirstOrDefault(t => string.Equals(t.Name, selectedTransferType, StringComparison.OrdinalIgnoreCase))?.Name ?? selectedTransferType)
                : new SelectList(new[] { "IMPS", "NEFT", "RTGS", "UPI", "Cash", "Cheque" }
                      .Select(n => new { Value = n, Text = n }), "Value", "Text", selectedTransferType);

            ViewBag.WalletTypeList = new SelectList(new[]
            {
                new { Value = "Main",        Text = "Main Wallet"       },
                new { Value = "BillPayment", Text = "Bill Payment Wallet"},
            }, "Value", "Text", selectedWalletType);
        }

        // ─── Payment Request Index ──────────────────────────────────────────────

        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Index(int? statusId = null, int? userId = null,
                                  DateTime? fromDate = null, DateTime? toDate = null, int? bankId = null, string refNo = null)
        {
            var all = _walletRepo.GetTransactions();

            // User filter ("Name - Company - Id" searchable list); tiles then count that user only
            int? uId = userId > 0 ? userId : null;
            if (uId.HasValue) all = all.Where(w => w.UserId == uId).ToList();

            // Date-to-date (on the request's added date), bank, and cheque / ref number search
            if (fromDate.HasValue && toDate.HasValue && toDate < fromDate) { var t = fromDate; fromDate = toDate; toDate = t; }
            if (fromDate.HasValue) all = all.Where(w => w.AddedDate >= fromDate.Value.Date).ToList();
            if (toDate.HasValue)   all = all.Where(w => w.AddedDate <  toDate.Value.Date.AddDays(1)).ToList();
            int? bId = bankId > 0 ? bankId : null;
            if (bId.HasValue) all = all.Where(w => w.BankAccountId == bId).ToList();
            refNo = string.IsNullOrWhiteSpace(refNo) ? null : refNo.Trim();
            if (refNo != null)
                all = all.Where(w => (w.Chequeno ?? "").IndexOf(refNo, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            ViewBag.FromDate = fromDate;
            ViewBag.ToDate   = toDate;
            ViewBag.BankId   = bId;
            ViewBag.RefNo    = refNo;
            ViewBag.BankList = _walletRepo.GetAllBankAccounts()
                .Where(b => b.UserId == null && b.ApiId == null)
                .Select(b => new SelectListItem
                {
                    Value    = b.Id.ToString(),
                    Text     = (string.IsNullOrWhiteSpace(b.BankName) ? b.HolderName : b.BankName)
                               + (string.IsNullOrWhiteSpace(b.AccountNo) || b.AccountNo.Length < 4 ? "" : " - " + b.AccountNo.Substring(b.AccountNo.Length - 4)),
                    Selected = b.Id == bId
                }).ToList();
            ViewBag.UserId   = uId;
            ViewBag.UserList = UserDisplay.GetUsers()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == uId }).ToList();

            // Pending covers 3 (pending), 5 (Hold — user top-up requests) and no status
            Func<WalletRequest, bool> isPending = w => w.StatusId == null || w.StatusId == 3 || w.StatusId == 5;
            var list = statusId == null ? all
                     : statusId == 3 || statusId == 5 ? all.Where(isPending).ToList()
                     : all.Where(w => w.StatusId == statusId).ToList();

            // Tiles always count everything, whatever filter is applied
            ViewBag.StatusId     = statusId;
            ViewBag.TotalCount   = all.Count;
            ViewBag.PendingCount = all.Count(isPending);
            ViewBag.ApprovedCount= all.Count(w => w.StatusId == 6);
            ViewBag.RejectedCount= all.Count(w => w.StatusId == 7);
            ViewBag.TotalAmount  = list.Sum(w => w.Amount);

            return View(list);
        }

        // ─── Add Money (Create) ─────────────────────────────────────────────────

        [HttpGet]
        public ActionResult AddMoney()
        {
            PopulateDropdowns();

            var refNo = DateTime.Now.ToString("yyyyMMddHHmmssfff");
            var model = new WalletRequest
            {
                WalletType   = "Main",
                TransferType = "IMPS",
                ChequeRefNo  = refNo,
                Remark       = refNo,
                PaymentDate  = DateTime.Today,
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult AddMoney(WalletRequest model)
        {
            if (!ModelState.IsValid)
            {
                PopulateDropdowns(model.UserId, model.BankAccountId,
                                  model.TransferType, model.WalletType);
                return View(model);
            }

            model.AddedBy = (int?)Session["UserId"];

            try
            {
                var result = _walletRepo.AddMoney(model);
                string message = AddMoneyMessage(result.Error);

                if (result.Success)
                {
                    TempData["SuccessMessage"] = message;
                    return RedirectToAction("Index");
                }

                ModelState.AddModelError("", message);
                PopulateDropdowns(model.UserId, model.BankAccountId,
                                  model.TransferType, model.WalletType);
                return View(model);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Wallet/AddMoney");
                ModelState.AddModelError("", "Unexpected error: " + ex.Message);
                PopulateDropdowns(model.UserId, model.BankAccountId,
                                  model.TransferType, model.WalletType);
                return View(model);
            }
        }

        // sp_AddUserWallet @error codes → message (0 / 6 / 7 are successes)
        private static string AddMoneyMessage(string code)
        {
            switch ((code ?? "0").Trim())
            {
                case "":
                case "0": return "Wallet has been updated.";
                case "7": return "Wallet with credit has been updated.";
                case "6": return "Outstanding balance debited.";
                case "2": return "Duplicate cheque / ref number.";
                case "3": return "Already approved.";
                case "4": return "Duplicate transaction for the same wallet request.";
                case "5": return "User's outstanding balance is too low.";
                case "Rollback": return "Nothing was saved: the database rolled the transaction back.";
                default:  return "Something went wrong (code " + code + ").";
            }
        }

        // ─── Edit ───────────────────────────────────────────────────────────────

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Edit(int id)
        {
            var req = _walletRepo.GetWalletRequestById(id);
            if (req == null) return HttpNotFound();
            if (req.StatusId == StatusApproved || req.StatusId == StatusRejected)
            {
                TempData["ErrorMessage"] = "Only pending requests can be edited (this one is already " + (req.StatusId == StatusApproved ? "approved" : "rejected") + ").";
                return RedirectToAction("Index");
            }

            PopulateDropdowns(req.UserId, req.BankAccountId,
                              req.TransferType ?? req.TrTypeName,
                              req.WalletType   ?? "Main");
            return View(req);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Edit(WalletRequest model)
        {
            if (!ModelState.IsValid)
            {
                PopulateDropdowns(model.UserId, model.BankAccountId,
                                  model.TransferType, model.WalletType);
                return View(model);
            }

            model.UpdatedById = (int?)Session["UserId"];

            int? curStatus = _walletRepo.GetWalletRequestById(model.Id)?.StatusId;
            if (curStatus == StatusApproved || curStatus == StatusRejected)
            {
                TempData["ErrorMessage"] = "Only pending requests can be edited.";
                return RedirectToAction("Index");
            }

            try
            {
                _walletRepo.UpdateWalletRequest(model);
                TempData["SuccessMessage"] = "Payment request updated successfully.";
                return RedirectToAction("Index");
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Wallet/Edit");
                ModelState.AddModelError("", "Error: " + ex.Message);
                PopulateDropdowns(model.UserId, model.BankAccountId,
                                  model.TransferType, model.WalletType);
                return View(model);
            }
        }

        // ─── Delete ─────────────────────────────────────────────────────────────

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Delete(int id)
        {
            if (_walletRepo.GetWalletRequestById(id)?.StatusId == StatusApproved)
            {
                // Deleting would hide a credit that stays in TxnLedger
                TempData["ErrorMessage"] = "Approved requests are already in the ledger and can't be deleted.";
                return RedirectToAction("Index");
            }

            try
            {
                _walletRepo.DeleteWalletRequest(id);
                TempData["SuccessMessage"] = "Payment request deleted.";
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Wallet/Delete");
                TempData["ErrorMessage"] = "Cannot delete: " + ex.Message;
            }
            return RedirectToAction("Index");
        }

        // ─── Approve / Reject (AJAX) ─────────────────────────────────────────────

        // StatusType: 3 = pending, 5 = Hold, 6 = Approved, 7 = Reject
        private const int StatusApproved = 6;
        private const int StatusRejected = 7;

        /// <summary>Admin's remark on approve / reject / credit clear (optional, max 200 chars); the user sees it in My Requests.</summary>
        private static string CleanRemark(string remark)
        {
            if (string.IsNullOrWhiteSpace(remark)) return null;
            remark = remark.Trim();
            return remark.Length > 200 ? remark.Substring(0, 200) : remark;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult Approve(int id, string remark)
        {
            try
            {
                int userId = (int)(Session["UserId"] ?? 0);
                // Credits the wallet through sp_AddUserWallet; only then is the request Approved
                var (ok, error) = _walletRepo.ApproveRequest(id, userId, CleanRemark(remark));
                return Json(ok
                    ? new { success = true,  message = "Request approved and wallet credited." }
                    : new { success = false, message = error });
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Wallet/Approve");
                return Json(new { success = false, message = ex.Message });
            }
        }

        // Credit clear: the request pays back the user's credit (outstanding) instead of adding balance.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public JsonResult ClearCredit(int id, string remark)
        {
            try
            {
                int userId = (int)(Session["UserId"] ?? 0);
                var (ok, error) = _walletRepo.ClearCredit(id, userId, CleanRemark(remark));
                return Json(ok
                    ? new { success = true,  message = "Request approved as credit clear: the user's outstanding was reduced (wallet balance unchanged)." }
                    : new { success = false, message = error });
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Wallet/ClearCredit");
                return Json(new { success = false, message = ex.Message });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult Reject(int id, string remark)
        {
            try
            {
                var req = _walletRepo.GetWalletRequestById(id);
                if (req == null)
                    return Json(new { success = false, message = "Request not found." });
                if (req.StatusId == StatusApproved)
                    return Json(new { success = false, message = "Approved requests can't be rejected." });

                int userId = (int)(Session["UserId"] ?? 0);
                _walletRepo.UpdateRequestStatus(id, StatusRejected, userId, CleanRemark(remark));
                return Json(new { success = true, message = "Request rejected." });
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Wallet/Reject");
                return Json(new { success = false, message = ex.Message });
            }
        }
    }
}
