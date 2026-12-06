using System;
using System.Data.SqlClient;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>Admin list of messages sent from the public website's Contact page.</summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.Support)]
    public class EnquiryController : Controller
    {
        [HttpGet]
        public ActionResult Index(string status = "open")
        {
            status = status == "handled" || status == "all" ? status : "open";
            var model = new ContactEnquiryListViewModel { Status = status };
            try
            {
                var repo = new ContactEnquiryRepository();
                model.Items = repo.GetList(status == "all" ? (bool?)null : status == "handled");
                model.OpenCount = repo.OpenCount();
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                TempData["ErrorMessage"] = "Table ContactEnquiry is missing. Run Database\\CreateContactEnquiryTable.sql once.";
            }
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult MarkHandled(long id, string status)
        {
            int userId = Session["UserId"] is int uid ? uid : 0;
            new ContactEnquiryRepository().MarkHandled(id, userId);
            TempData["SuccessMessage"] = "Enquiry #" + id + " marked as handled.";
            return RedirectToAction("Index", new { status });
        }
    }
}
