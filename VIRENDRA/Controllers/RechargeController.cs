using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Web.Mvc;
using Newtonsoft.Json.Linq;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;
using VIRENDRA.Services;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer, RoleConstants.Support)]
    public class RechargeController : Controller
    {
        private readonly RechargeService     _rechargeSvc;
        private readonly IRechargeRepository _rechargeRepo;

        public RechargeController(RechargeService rechargeSvc, IRechargeRepository rechargeRepo)
        {
            _rechargeSvc  = rechargeSvc;
            _rechargeRepo = rechargeRepo;
        }

        [HttpGet]
        public ActionResult Index()
        {
            var vm = BuildViewModel(null);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(RechargeRequestModel req)
        {
            if (!ModelState.IsValid)
            {
                var vmFail = BuildViewModel(null);
                vmFail.Request = req;
                return View(vmFail);
            }

            int userId     = (int)Session["UserId"];
            int addedById  = userId;

            var result = _rechargeSvc.ProcessRecharge(req, userId, addedById);

            // Post → Redirect → Get: refreshing the receipt never re-submits the recharge
            TempData["RechargeResult"] = result;
            TempData["RechargeInput"]  = req;
            return result.RecId > 0
                ? RedirectToAction("Receipt", new { id = result.RecId })
                : RedirectToAction("Receipt");
        }

        // Result page after "Proceed → Confirm". With an id it reads the recharge from the
        // database (owner or admin only); without one it shows a request that was rejected
        // before a recharge row was created (e.g. low balance), from TempData.
        [HttpGet]
        public ActionResult Receipt(long? id)
        {
            var result = TempData["RechargeResult"] as RechargeResult;
            var input  = TempData["RechargeInput"] as RechargeRequestModel;

            RechargeReceipt receipt = null;
            if (id > 0)
            {
                receipt = _rechargeRepo.GetRechargeReceipt(id.Value, IsAdmin ? (int?)null : CurrentUserId);
                if (receipt == null) return HttpNotFound();
            }
            else if (result != null && input != null)
            {
                var op = _rechargeRepo.GetActiveOperators().FirstOrDefault(o => o.Id == input.OperatorId);
                var ci = _rechargeRepo.GetCircles().FirstOrDefault(c => c.Id == input.CircleId);
                receipt = new RechargeReceipt
                {
                    UserTxnId   = result.UserTxnId ?? input.UserTxnId,
                    CustomerNo  = input.CustomerNo,
                    Operator    = op?.Name ?? "-",
                    Circle      = ci?.Name,
                    Amount      = input.Amount,
                    StatusId    = result.IsPending ? 3 : (result.Success ? 1 : 2),
                    RequestTime = DateTime.Now
                };
            }
            else
            {
                return RedirectToAction("Index");
            }

            receipt.Message = result?.Message;
            return View(receipt);
        }

        private int  CurrentUserId => Session["UserId"] is int uid ? uid : 0;
        private bool IsAdmin => Session["RoleId"] is byte r && (r == RoleConstants.SuperAdmin || r == RoleConstants.Admin);

        // ────────────────────────────────────────────────────────────────────
        // FETCH OPERATOR — auto-detect operator + circle from a 10-digit number
        // via the external Plan API (Services\PlanApiService), mapped to our Circle id.
        // ────────────────────────────────────────────────────────────────────
        [HttpGet]
        public JsonResult FetchOperator(string number)
        {
            var r = PlanApiService.FetchOperator(number, _rechargeRepo.GetCircles());
            if (!r.Success)
                return Json(new { success = false, message = r.Message }, JsonRequestBehavior.AllowGet);

            // Operator is matched on the client by NAME (contains), not by id.
            return Json(new
            {
                success      = true,
                operatorName = r.OperatorName,
                circleName   = r.CircleName,
                circleCode   = r.CircleCode,
                circleId     = r.LocalCircle?.Id ?? 0
            }, JsonRequestBehavior.AllowGet);
        }

        // ────────────────────────────────────────────────────────────────────
        // BROWSE PLANS — prepaid plans from the external BrowsePlan2 API.
        // ────────────────────────────────────────────────────────────────────
        [HttpGet]
        public JsonResult BrowsePlans(string operatorName, string opCode, int circleId, string circleName)
        {
            var r = PlanApiService.BrowsePlans(operatorName, opCode, circleName);
            if (!r.Success)
                return Json(new { success = false, message = r.Message }, JsonRequestBehavior.AllowGet);

            // Project to camelCase keys so the client JS (cat.plans, p.amount …) binds.
            var result = r.Categories.Select(c => new
            {
                name     = c.Name,
                fullName = c.FullName,
                plans    = c.Plans.Select(p => new
                {
                    id            = p.Id,
                    amount        = p.Amount,
                    validity      = p.Validity,
                    validityDays  = p.ValidityDays,
                    talktime      = p.Talktime,
                    benefit       = p.Benefit,
                    calls         = p.Calls,
                    sms           = p.Sms,
                    data          = p.Data,
                    subscriptions = p.Subscriptions
                }).ToList()
            }).ToList();

            return Json(new { success = true, categories = result }, JsonRequestBehavior.AllowGet);
        }

        private RechargeFormViewModel BuildViewModel(RechargeResult result)
        {
            var operators = _rechargeRepo.GetActiveOperators();
            var circles   = _rechargeRepo.GetCircles();

            return new RechargeFormViewModel
            {
                OperatorList   = new System.Web.Mvc.SelectList(operators, "Id", "Name"),
                CircleList     = new System.Web.Mvc.SelectList(circles,   "Id", "Name"),
                Operators      = operators,
                Circles        = circles,
                RecentRecharges= _rechargeRepo.GetRecentRecharges(
                                    Session["UserId"] is int uid ? uid : 0),
                Result         = result,
                Request        = new RechargeRequestModel()
            };
        }
    }
}
