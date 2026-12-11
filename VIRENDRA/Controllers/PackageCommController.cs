using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer, RoleConstants.Support)]
    public class PackageCommController : Controller
    {
        private readonly IPackageRepository _repo;

        public PackageCommController(IPackageRepository repo) { _repo = repo; }

        // Show all operators for a package with their commission — SuperAdmin / Admin only
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Index(int packageId)
        {
            var pkg = _repo.GetPackageById(packageId);
            if (pkg == null) return HttpNotFound();

            ViewBag.Package = pkg;
            return View(_repo.GetCommissionsByPackage(packageId));
        }

        // ── Range-wise margin (PackageCommRange) ─────────────────────────────

        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Range(int packageId)
        {
            var pkg = _repo.GetPackageById(packageId);
            if (pkg == null) return HttpNotFound();

            var rr = new PackageRangeRepository();
            return View(new PackageRangeViewModel
            {
                Package = pkg,
                Rows = rr.GetByPackage(packageId),
                Operators = rr.GetOperators(),
                Circles = rr.GetCircles()
            });
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult AddRange(int packageId, int? opId, int? circleId, int minVal, int maxVal,
            decimal commAmt, int amtTypeId, int commTypeId)
        {
            if (_repo.GetPackageById(packageId) == null) return HttpNotFound();

            var row = new PackageCommRangeRow
            {
                PackId = packageId,
                OpFilter = opId > 0 ? opId.ToString() : null,
                CircleFilter = circleId > 0 ? circleId.ToString() : null,
                MinVal = minVal,
                MaxVal = maxVal,
                CommAmt = commAmt,
                AmtTypeId = amtTypeId == 4 ? 4 : 5,
                CommTypeId = commTypeId == 1 ? 1 : 2
            };

            var rr = new PackageRangeRepository();
            string error =
                  minVal < 1 || maxVal < minVal ? "Amount range is invalid: From must be 1 or more and To must not be less than From."
                : commAmt < 0 ? "Margin must be 0 or more."
                : row.CommTypeId == 2 && commAmt > 100 ? "Percent margin cannot be over 100."
                : rr.Overlaps(row) ? "This range overlaps an existing row for the same operator and circle."
                : null;

            if (error != null)
                TempData["ErrorMessage"] = error;
            else
            {
                rr.Add(row, Session["UserId"] is int u ? u : 0);
                TempData["SuccessMessage"] = "Range Rs " + minVal + " - " + maxVal + " added.";
            }
            return RedirectToAction("Range", new { packageId });
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult DeleteRange(int packageId, int id)
        {
            new PackageRangeRepository().Delete(id, packageId);
            TempData["SuccessMessage"] = "Range removed.";
            return RedirectToAction("Range", new { packageId });
        }

        // Bulk save commissions from the grid form
        [HttpPost, ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult SaveAll(int packageId, int[] operatorId, string[] commType, decimal[] commValue, bool[] isActive)
        {
            for (int i = 0; i < operatorId.Length; i++)
            {
                _repo.SaveCommission(new PackageComm
                {
                    PackageId  = packageId,
                    OperatorId = operatorId[i],
                    CommType   = commType[i],
                    CommValue  = commValue[i],
                    IsActive   = isActive != null && i < isActive.Length && isActive[i]
                });
            }

            TempData["SuccessMessage"] = "Commissions saved successfully.";
            return RedirectToAction("Index", new { packageId });
        }

        // API User / Retailer — view own package commission
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer)]
        public ActionResult MyCommission()
        {
            if (Session["UserId"] is int userId)
            {
                var list = _repo.GetCommissionsByUser(userId);
                // Client change #16: users also see their range-wise margin
                ViewBag.Ranges = new VIRENDRA.Data.PackageRangeRepository().GetByUser(userId);
                return View(list);
            }
            return RedirectToAction("Login", "Auth");
        }
    }
}
