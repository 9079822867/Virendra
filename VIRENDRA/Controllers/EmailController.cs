using System;
using System.Data.SqlClient;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;
using VIRENDRA.Services;

namespace VIRENDRA.Controllers
{
    /// <summary>Setup > Email Settings (client change #18): the SMTP account mail is sent from, a test send and the mail log.</summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
    public class EmailController : Controller
    {
        private const int LogRows = 50;
        private readonly EmailRepository _repo = new EmailRepository();

        private int CurrentUserId => Convert.ToInt32(Session["UserId"] ?? 0);

        [HttpGet]
        public ActionResult Index() => View(Load());

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(EmailSettingsViewModel model, bool clearPassword = false)
        {
            EmailSetting s = model?.Setting ?? new EmailSetting();
            s.Provider  = Clean(s.Provider) ?? "Custom";
            s.SmtpHost  = Clean(s.SmtpHost);
            s.Username  = Clean(s.Username);
            s.Password  = string.IsNullOrEmpty(s.Password) ? null : s.Password;   // empty = keep the saved one
            s.FromEmail = Clean(s.FromEmail);
            s.FromName  = Clean(s.FromName);
            s.ReplyTo   = Clean(s.ReplyTo);

            if (s.IsEnabled && !s.IsConfigured)
                ModelState.AddModelError("Setting.SmtpHost", "Enter the SMTP host and from email before switching email on.");

            if (!ModelState.IsValid)
            {
                var vm = Load();
                vm.Setting = s;
                vm.Setting.Password = null;
                return View(vm);
            }

            try
            {
                _repo.SaveSetting(s, CurrentUserId);
                if (clearPassword && s.Password == null) _repo.ClearPassword(CurrentUserId);
                TempData["SuccessMessage"] = s.IsEnabled
                    ? "Email settings saved. Send a test below to make sure mail goes out."
                    : "Email settings saved. Email sending is switched off.";
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                TempData["ErrorMessage"] = "Email tables are missing: run Database/AddEmailSetting.sql on the database first.";
            }
            return RedirectToAction("Index");
        }

        /// <summary>Sends a test mail with the saved settings (works even while email is switched off).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Test(string testEmail)
        {
            testEmail = Clean(testEmail);
            if (testEmail == null || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(testEmail))
            {
                TempData["ErrorMessage"] = "Enter a valid email address for the test.";
                return RedirectToAction("Index");
            }

            try
            {
                EmailSetting s = _repo.GetSetting();
                var r = EmailService.Send(s, _repo, testEmail, SiteInfo.Name + " – test email",
                    "<p>This is a test email from <b>" + System.Web.HttpUtility.HtmlEncode(SiteInfo.Name) + "</b>.</p>" +
                    "<p>If you can read this, your Email Settings work.</p>", "Test", CurrentUserId);
                if (r.Sent) TempData["SuccessMessage"] = "Test email accepted by the mail server. Check the inbox (and spam) of " + testEmail + ".";
                else        TempData["ErrorMessage"]   = "Test email failed: " + r.Message;
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                TempData["ErrorMessage"] = "Email tables are missing: run Database/AddEmailSetting.sql on the database first.";
            }
            return RedirectToAction("Index");
        }

        private EmailSettingsViewModel Load()
        {
            var vm = new EmailSettingsViewModel();
            try
            {
                vm.Setting     = _repo.GetSetting();
                vm.HasPassword = !string.IsNullOrEmpty(vm.Setting.Password);
                vm.Setting.Password = null;   // never render the password
                vm.Log         = _repo.RecentLog(LogRows);
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                vm.TablesMissing = true;
            }
            return vm;
        }

        private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
