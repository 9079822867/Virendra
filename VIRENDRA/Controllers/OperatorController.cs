using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.Support)]
    public class OperatorController : Controller
    {
        private readonly IPackageRepository _repo;

        public OperatorController(IPackageRepository repo) { _repo = repo; }

        public ActionResult Index()
        {
            return View(_repo.GetAllOperators());
        }

        public ActionResult Create()
        {
            PopulateOperatorTypes(null);
            return View(new Operator { IsActive = true });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Create(Operator model)
        {
            if (string.IsNullOrWhiteSpace(model.Name))
                ModelState.AddModelError("Name", "Operator name is required.");

            if (!ModelState.IsValid)
            {
                PopulateOperatorTypes(model.OpTypeId);
                return View(model);
            }

            _repo.CreateOperator(model);
            TempData["SuccessMessage"] = "Operator created successfully.";
            return RedirectToAction("Index");
        }

        public ActionResult Edit(int id)
        {
            var op = _repo.GetOperatorById(id);
            if (op == null) return HttpNotFound();
            PopulateOperatorTypes(op.OpTypeId);
            return View(op);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Edit(Operator model)
        {
            if (string.IsNullOrWhiteSpace(model.Name))
                ModelState.AddModelError("Name", "Operator name is required.");

            if (!ModelState.IsValid)
            {
                PopulateOperatorTypes(model.OpTypeId);
                return View(model);
            }

            _repo.UpdateOperator(model);
            TempData["SuccessMessage"] = "Operator updated successfully.";
            return RedirectToAction("Index");
        }

        // Builds the OperatorType dropdown (1=Prepaid, 2=Postpaid, 3=DTH)
        private void PopulateOperatorTypes(int? selectedId)
        {
            ViewBag.OperatorTypes = new SelectList(
                _repo.GetOperatorTypes(), "Id", "TypeName", selectedId);
        }

        // Operator list on/off switch. Off = every recharge for this operator is refused
        // ("Operator is offline") before any debit — see RechargeService.ProcessRecharge.
        [HttpPost, ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public JsonResult Toggle(int id, bool isActive)
        {
            try
            {
                _repo.SetOperatorActive(id, isActive, (int?)Session["UserId"]);
                return Json(new { success = true, isActive });
            }
            catch (System.Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Code, "Operator/Toggle");
                return Json(new { success = false, message = "Could not change the operator status." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Delete(int id)
        {
            _repo.DeleteOperator(id);
            TempData["SuccessMessage"] = "Operator deactivated.";
            return RedirectToAction("Index");
        }
    }
}
