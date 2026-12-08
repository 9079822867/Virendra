using System;
using System.Data.SqlClient;
using System.Security.Cryptography;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;
using VIRENDRA.Services;

namespace VIRENDRA.Controllers
{
    /// <summary>Setup > SMS Settings: the SMS provider used for OTPs, a test send and the SMS log.</summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
    public class SmsController : Controller
    {
        private const int LogRows = 50;
        private readonly SmsRepository _repo = new SmsRepository();

        private int CurrentUserId => Convert.ToInt32(Session["UserId"] ?? 0);

        [HttpGet]
        public ActionResult Index() => View(Load(null));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(SmsSettingsViewModel model, bool clearApiKey = false)
        {
            SmsSetting s = model?.Setting ?? new SmsSetting();
            s.HttpMethod = string.Equals(s.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase) ? "POST" : "GET";
            s.Provider   = Clean(s.Provider) ?? "Custom";
            s.Url        = Clean(s.Url);

            if (s.Url != null && !(s.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                                   s.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                ModelState.AddModelError("Setting.Url", "The API URL must start with https://");
            if (s.IsEnabled && s.Url == null)
                ModelState.AddModelError("Setting.Url", "Enter the provider's API URL before switching SMS on.");
            if (s.IsEnabled && string.IsNullOrWhiteSpace(s.OtpMessage) && (s.Url + s.PostBody).Contains("{message}"))
                ModelState.AddModelError("Setting.OtpMessage", "Enter the OTP message text.");

            if (!ModelState.IsValid)
            {
                var vm = Load(null);
                vm.Setting = s;
                return View(vm);
            }

            // The key is never sent to the browser: empty box = keep the saved one
            s.ApiKey = Clean(s.ApiKey);
            s.PostBody = Clean(s.PostBody); s.ContentType = Clean(s.ContentType); s.Headers = Clean(s.Headers);
            s.SenderId = Clean(s.SenderId); s.TemplateId = Clean(s.TemplateId);
            s.OtpMessage = Clean(s.OtpMessage); s.SuccessText = Clean(s.SuccessText);

            try
            {
                _repo.SaveSetting(s, CurrentUserId);
                if (clearApiKey && s.ApiKey == null) _repo.ClearApiKey(CurrentUserId);
                TempData["SuccessMessage"] = s.IsEnabled
                    ? "SMS settings saved. OTPs will now be sent by SMS — send a test below to make sure."
                    : "SMS settings saved. SMS sending is switched off.";
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                TempData["ErrorMessage"] = "SMS tables are missing: run Database/AddSmsGateway.sql on the database first.";
            }
            return RedirectToAction("Index");
        }

        /// <summary>Sends a test OTP with the saved settings (works even while SMS is switched off).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Test(string testMobile)
        {
            if (SmsService.NormalizeMobile(testMobile) == null)
            {
                TempData["ErrorMessage"] = "Enter a valid 10-digit mobile number for the test.";
                return RedirectToAction("Index");
            }

            try
            {
                SmsSetting s = _repo.GetSetting();
                if (!s.IsConfigured)
                {
                    TempData["ErrorMessage"] = "Save the provider's API URL first.";
                    return RedirectToAction("Index");
                }

                string otp = RandomOtp();
                SmsResult r = SmsService.Send(s, CurrentUserId, testMobile, otp, 10, "Test");
                if (r.Sent)
                    TempData["SuccessMessage"] = "Test SMS accepted by the provider. Check the phone for OTP " + otp + ".";
                else
                    TempData["ErrorMessage"] = "Test SMS failed: " + r.Message +
                        (string.IsNullOrEmpty(r.Response) ? "" : " — provider said: " + Short(r.Response));
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                TempData["ErrorMessage"] = "SMS tables are missing: run Database/AddSmsGateway.sql on the database first.";
            }
            return RedirectToAction("Index", new { mobile = testMobile });
        }

        private SmsSettingsViewModel Load(string testMobile)
        {
            var vm = new SmsSettingsViewModel { TestMobile = testMobile ?? Request.QueryString["mobile"] };
            try
            {
                vm.Setting   = _repo.GetSetting();
                vm.HasApiKey = !string.IsNullOrEmpty(vm.Setting.ApiKey);
                vm.Setting.ApiKey = null;   // never render the key
                vm.Log       = _repo.RecentLog(LogRows);
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                vm.TablesMissing = true;
            }
            return vm;
        }

        private static string RandomOtp()
        {
            using (var rng = RandomNumberGenerator.Create())
            {
                var b = new byte[4];
                rng.GetBytes(b);
                return (BitConverter.ToUInt32(b, 0) % 900000 + 100000).ToString();
            }
        }

        private static string Short(string s) => s.Length <= 200 ? s : s.Substring(0, 200) + "…";

        private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
