using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>
    /// One way to show a user everywhere (reports and every user dropdown):
    /// "Name - Company - Id", e.g. "Ramesh Kumar - Shree Mobile - 42".
    /// Name = UserProfile.FullName, else Username; Company = UserProfile.ORGName (left out when empty).
    /// </summary>
    public static class UserDisplay
    {
        /// <summary>
        /// SQL text for the display name. <paramref name="u"/> is the [User] alias; <paramref name="up"/> an
        /// alias that has FullName and ORGName, e.g. from <see cref="ProfileApply"/>.
        /// </summary>
        public static string Sql(string u = "u", string up = "up") =>
            "CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(" + up + ".FullName)), ''), " + u + ".Username), " +
            "CASE WHEN NULLIF(LTRIM(RTRIM(" + up + ".ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(" + up + ".ORGName)) END, " +
            "' - ', " + u + ".Id)";

        /// <summary>OUTER APPLY giving <paramref name="up"/>.FullName / ORGName / MobileNumber for user alias <paramref name="u"/>.</summary>
        public static string ProfileApply(string u = "u", string up = "up") =>
            "OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName, p.MobileNumber FROM UserProfile p WHERE p.UserId = " + u + ".Id) " + up;

        /// <summary>Every user that is not deleted, as Id + "Name - Company - Id", sorted by name.</summary>
        public static List<LookupOption> GetUsers()
        {
            string conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");

            using (var c = new SqlConnection(conn))
                return c.Query<LookupOption>(
                    "SELECT u.Id, " + Sql() + " AS Name FROM [User] u " + ProfileApply() +
                    " WHERE u.IsDeleted = 0 ORDER BY 2").ToList();
        }

        public static List<LookupItem> GetUserItems()
            => GetUsers().Select(x => new LookupItem { Id = x.Id, Name = x.Name }).ToList();
    }
}
