using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;

namespace VIRENDRA
{
    public class RouteConfig
    {
        public static void RegisterRoutes(RouteCollection routes)
        {
            routes.IgnoreRoute("{resource}.axd/{*pathInfo}");

            // Prevent MVC from intercepting Web API requests
            routes.IgnoreRoute("api/{*pathInfo}");

            // Public website: short URLs (/about, /contact, /privacy-policy …)
            routes.MapRoute("SiteAbout",    "about",                 new { controller = "Site", action = "About" });
            // not "/services": the project's Services folder makes IIS answer that path with 403
            routes.MapRoute("SiteServices", "our-services",          new { controller = "Site", action = "Services" });
            routes.MapRoute("SiteContact",  "contact",               new { controller = "Site", action = "Contact" });
            routes.MapRoute("SitePrivacy",  "privacy-policy",        new { controller = "Site", action = "Privacy" });
            routes.MapRoute("SiteTerms",    "terms-and-conditions",  new { controller = "Site", action = "Terms" });
            routes.MapRoute("SiteRefund",   "refund-policy",         new { controller = "Site", action = "Refund" });

            // Admin Services pages: no default action, so links are always "/Services/Index" —
            // bare "/Services" is the Services code folder and IIS answers it with 403.14.
            routes.MapRoute("ServicesAdmin", "Services/{action}/{id}",
                new { controller = "Services", id = UrlParameter.Optional });

            // "/" opens the public home page; the portal starts at /Home/Dashboard after login
            routes.MapRoute(
                name: "Default",
                url: "{controller}/{action}/{id}",
                defaults: new { controller = "Site", action = "Index", id = UrlParameter.Optional }
            );
        }
    }
}
