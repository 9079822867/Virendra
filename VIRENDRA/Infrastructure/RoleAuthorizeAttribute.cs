using System.Web;
using System.Web.Mvc;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Restricts access to controllers/actions based on the RoleId stored in Session.
    /// Usage: [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
    /// </summary>
    public class RoleAuthorizeAttribute : AuthorizeAttribute
    {
        private readonly byte[] _allowedRoles;

        public RoleAuthorizeAttribute(params byte[] allowedRoles)
        {
            _allowedRoles = allowedRoles;
        }

        protected override bool AuthorizeCore(HttpContextBase httpContext)
        {
            if (!base.AuthorizeCore(httpContext))
                return false;

            var session = httpContext.Session;
            if (session == null || session["RoleId"] == null)
                return false;

            byte roleId = (byte)session["RoleId"];
            bool codeAllows = false;
            foreach (byte allowed in _allowedRoles)
            {
                if (roleId == allowed) { codeAllows = true; break; }
            }

            // Role Permission setting (client #22): a saved row can block a module the code allows,
            // or open one to a staff role it lists as grantable. Nothing saved = code rule only.
            string controller = httpContext.Items[ItemController] as string;
            string action     = httpContext.Items[ItemAction] as string;
            return Permissions.Authorize(roleId, controller, action,
                string.Equals(httpContext.Request.HttpMethod, "POST", System.StringComparison.OrdinalIgnoreCase),
                codeAllows);
        }

        private const string ItemController = "__perm_controller";
        private const string ItemAction     = "__perm_action";

        public override void OnAuthorization(AuthorizationContext filterContext)
        {
            // AuthorizeCore only gets the HttpContext; hand it this action's names (child actions included).
            var items = filterContext.HttpContext.Items;
            items[ItemController] = filterContext.ActionDescriptor.ControllerDescriptor.ControllerName;
            items[ItemAction]     = filterContext.ActionDescriptor.ActionName;
            base.OnAuthorization(filterContext);
        }

        protected override void HandleUnauthorizedRequest(AuthorizationContext filterContext)
        {
            if (filterContext.HttpContext.User.Identity.IsAuthenticated &&
                filterContext.HttpContext.Session?["RoleId"] != null &&
                filterContext.HttpContext.Request.IsAjaxRequest())
            {
                filterContext.Result = new JsonResult
                {
                    Data = new { success = false, message = "You do not have permission for this action." },
                    JsonRequestBehavior = JsonRequestBehavior.AllowGet
                };
                return;
            }

            var session = filterContext.HttpContext.Session;
            if (filterContext.HttpContext.User.Identity.IsAuthenticated &&
                (session == null || session["RoleId"] == null))
            {
                // Session expired but the forms cookie survived (Remember me): sign in again
                // instead of showing "Unauthorized" forever.
                System.Web.Security.FormsAuthentication.SignOut();
                base.HandleUnauthorizedRequest(filterContext);
                return;
            }

            if (filterContext.HttpContext.User.Identity.IsAuthenticated)
            {
                // Logged in but wrong role → 403 page
                filterContext.Result = new ViewResult { ViewName = "Unauthorized" };
            }
            else
            {
                base.HandleUnauthorizedRequest(filterContext);
            }
        }
    }
}
