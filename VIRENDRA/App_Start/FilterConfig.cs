using System.Web;
using System.Web.Mvc;

namespace VIRENDRA
{
    public class FilterConfig
    {
        public static void RegisterGlobalFilters(GlobalFilterCollection filters)
        {
            filters.Add(new VIRENDRA.Infrastructure.LogExceptionAttribute());   // saves to ExceptionLog
            filters.Add(new HandleErrorAttribute());
            filters.Add(new VIRENDRA.Infrastructure.RefreshUserBalanceAttribute());
            filters.Add(new VIRENDRA.Infrastructure.KycGateAttribute());
            filters.Add(new VIRENDRA.Infrastructure.ActivityLogAttribute());
            filters.Add(new VIRENDRA.Infrastructure.LastPageAttribute());
        }
    }
}
