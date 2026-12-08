using System;
using System.Web;
using System.Web.Mvc;
using System.Web.Security;
using VIRENDRA.Data;
using VIRENDRA.Models;
using VIRENDRA.Infrastructure;

namespace VIRENDRA.Controllers
{
    public class AuthController : Controller
    {
        private readonly IUserRepository _userRepository;

        public AuthController(IUserRepository userRepository)
        {
            _userRepository = userRepository;
        }

        // GET: Auth/Login
        [HttpGet]
        public ActionResult Login(string returnUrl)
        {
            // Already signed in (e.g. a second tab): go on instead of showing a form whose
            // anti-forgery token would no longer match the signed-in user.
            if (Session["UserId"] != null && User.Identity.IsAuthenticated)
                return LastPageAttribute.IsSafe(returnUrl, Url) ? (ActionResult)Redirect(returnUrl)
                                                                : RedirectToAction("Dashboard", "Home");

            return View(new LoginModel { ReturnUrl = LastPageAttribute.IsSafe(returnUrl, Url) ? returnUrl : null });
        }

        // POST: Auth/Login
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Login(LoginModel model)
        {
            if (ModelState.IsValid)
            {
                string ip       = ClientAddress.Get(Request);
                string username = (model.Username ?? string.Empty).Trim();

                // Brute-force guard: too many wrong passwords from this IP or for this username
                TimeSpan? wait = LoginRateLimiter.LoginBlocked(ip, username);
                if (wait != null)
                {
                    ModelState.AddModelError("", LoginRateLimiter.Message(wait.Value));
                    return View(model);
                }

                User user = _userRepository.GetUserByUsername(username);

                // Unknown user and wrong password get the same answer, so usernames can't be probed
                // (in production, use proper password hashing like BCrypt)
                if (user == null || user.Password != model.Password)
                {
                    if (user != null) _userRepository.UpdateRetryCount(user.Id, user.RetryCount + 1);
                    TimeSpan? blocked = LoginRateLimiter.LoginFailed(ip, username);
                    ModelState.AddModelError("", blocked != null
                        ? LoginRateLimiter.Message(blocked.Value)
                        : "Invalid username or password");
                    return View(model);
                }

                // Account state is only revealed to someone who knows the password
                if (user.IsLocked || user.IsDeleted || !user.IsActive)
                {
                    ModelState.AddModelError("", user.IsLocked
                        ? "Your account is locked. Please contact administrator."
                        : "Your account is inactive. Please contact administrator.");
                    return View(model);
                }

                {
                    LoginRateLimiter.LoginSucceeded(username);
                    _userRepository.UpdateRetryCount(user.Id, 0);

                    // User.LoginIP is the API IP whitelist (API Keys page) — a web sign-in must not overwrite it

                    // Drop anything left in the session from before sign-in (session fixation);
                    // RoleAuthorizeAttribute also checks the session belongs to the signed-in user.
                    Session.Clear();

                    // Set authentication cookie
                    FormsAuthentication.SetAuthCookie(user.Username, model.RememberMe);
                    Session["UserId"]   = user.Id;
                    Session["Username"] = user.Username;
                    Session["RoleId"]   = user.RoleId ?? RoleConstants.Retailer;
                    Session["UserBal"]  = user.UserBal ?? 0m;

                    // Non-admin users must finish KYC (admin approval) before using the portal
                    byte roleId = (byte)Session["RoleId"];
                    if (roleId != RoleConstants.SuperAdmin && roleId != RoleConstants.Admin)
                    {
                        bool kycApproved = false;
                        try { kycApproved = new KycRepository().IsApproved(user.Id); }
                        catch { /* treat as not approved */ }

                        Session["KycApproved"] = kycApproved;
                        if (!kycApproved) return RedirectToAction("Index", "Kyc");
                    }

                    // Back to where the user was: the page that sent them to sign in, else the last page
                    // this same user had open before Sign out / session expiry (LastPageAttribute).
                    string back = LastPageAttribute.IsSafe(model.ReturnUrl, Url)
                        ? model.ReturnUrl
                        : LastPageAttribute.GetFor(Request, user.Id, Url);
                    if (back != null) return Redirect(back);

                    return RedirectToAction("Dashboard", "Home");
                }
            }

            return View(model);
        }

        /// <summary>
        /// A login form opened before signing in elsewhere (another tab, back button) posts a token
        /// made for "no user"; MVC then throws HttpAntiForgeryException (was a 500 page). Start over.
        /// </summary>
        protected override void OnException(ExceptionContext filterContext)
        {
            if (filterContext.Exception is HttpAntiForgeryException)
            {
                // Usually a double-clicked Sign in: the first post signed in, the second carries the old token.
                // Keep going to the page the user was signing in for.
                string back = Request.Unvalidated.Form["ReturnUrl"];
                bool safe   = LastPageAttribute.IsSafe(back, Url);
                filterContext.ExceptionHandled = true;
                filterContext.Result = Session != null && Session["UserId"] != null
                    ? (safe ? (ActionResult)Redirect(back) : RedirectToAction("Dashboard", "Home"))
                    : RedirectToAction("Login", new { returnUrl = safe ? back : null });
                return;
            }
            base.OnException(filterContext);
        }

        // GET: Auth/Logout
        public ActionResult Logout()
        {
            FormsAuthentication.SignOut();
            Session.Clear();
            return RedirectToAction("Login");
        }

        // GET: Auth/Index
        public ActionResult Index()
        {
            return View();
        }
    }
}
