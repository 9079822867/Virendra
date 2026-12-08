using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>Reads and writes dbo.ActivityLog.</summary>
    public class ActivityLogRepository
    {
        // Column sizes of dbo.ActivityLog
        public const int NameMax = 200, IpMax = 50, PageMax = 100, RemarkMax = 4000;

        private readonly string _conn;

        public ActivityLogRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        public void Insert(int? userId, string activityName, string ipAddress, string activityPage, string remark)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO ActivityLog (UserId, ActivityName, ActivityDate, IPAddress, ActivityPage, Remark)
                    VALUES (@UserId, @ActivityName, GETDATE(), @IPAddress, @ActivityPage, @Remark)",
                    new
                    {
                        UserId       = userId,
                        ActivityName = Cut(activityName, NameMax),
                        IPAddress    = Cut(ipAddress, IpMax),
                        ActivityPage = Cut(activityPage, PageMax),
                        Remark       = Cut(remark, RemarkMax)
                    });
        }

        public (List<ActivityLogEntry> Items, int Total) Search(DateTime fromDate, DateTime toDate, int? userId,
            string activity, string ipAddress, string search, int page, int pageSize)
        {
            const string where = @"
                WHERE l.ActivityDate >= @FromDate
                  AND l.ActivityDate <  DATEADD(DAY, 1, @ToDate)
                  AND (@UserId   IS NULL OR l.UserId = @UserId)
                  AND (@Activity IS NULL OR l.ActivityName LIKE '%' + @Activity + '%')
                  AND (@IP       IS NULL OR l.IPAddress LIKE @IP + '%')
                  AND (@Search   IS NULL OR l.Remark LIKE '%' + @Search + '%'
                                         OR l.ActivityPage LIKE '%' + @Search + '%'
                                         OR u.Username LIKE '%' + @Search + '%'
                                         OR up.FullName LIKE '%' + @Search + '%'
                                         OR up.ORGName LIKE '%' + @Search + '%')";

            string sql = @"
                SELECT COUNT(*) FROM ActivityLog l WITH (NOLOCK)
                LEFT JOIN [User] u ON u.Id = l.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up " + where + @";

                SELECT l.Id, l.UserId, CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id) AS UserName, l.ActivityName, l.ActivityDate,
                       l.IPAddress, l.ActivityPage, l.Remark
                FROM ActivityLog l WITH (NOLOCK)
                LEFT JOIN [User] u ON u.Id = l.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up " + where + @"
                ORDER BY l.Id DESC
                OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;";

            var args = new
            {
                FromDate = fromDate.Date,
                ToDate   = toDate.Date,
                UserId   = userId,
                Activity = Blank(activity),
                IP       = Blank(ipAddress),
                Search   = Blank(search),
                Skip     = (Math.Max(page, 1) - 1) * pageSize,
                Take     = pageSize
            };

            using (var c = new SqlConnection(_conn))
            using (var multi = c.QueryMultiple(sql, args, commandTimeout: 120))
            {
                int total = multi.ReadSingle<int>();
                var items = multi.Read<ActivityLogEntry>().ToList();
                return (items, total);
            }
        }

        /// <summary>Activity counts grouped by "user", "activity" or "date".</summary>
        public List<ActivitySummaryRow> Summary(string groupBy, DateTime fromDate, DateTime toDate,
            int? userId, string activity)
        {
            // Fixed expressions per grouping — never built from user input.
            string select, group, order;
            switch (groupBy)
            {
                case "activity":
                    select = "l.ActivityName";
                    group  = "l.ActivityName";
                    order  = "COUNT(*) DESC";
                    break;
                case "date":
                    select = "CAST(l.ActivityDate AS date) AS Day";
                    group  = "CAST(l.ActivityDate AS date)";
                    order  = "CAST(l.ActivityDate AS date) DESC";
                    break;
                default:
                    select = "l.UserId, CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id) AS UserName";
                    group  = "l.UserId, u.Id, u.Username, up.FullName, up.ORGName";
                    order  = "COUNT(*) DESC";
                    break;
            }

            string sql = @"
                SELECT " + select + @",
                    COUNT(*) AS Total,
                    SUM(CASE WHEN l.ActivityName IN ('Login', 'App Login') THEN 1 ELSE 0 END)               AS Logins,
                    SUM(CASE WHEN l.ActivityName IN ('Login Failed', 'App Login Failed') THEN 1 ELSE 0 END) AS FailedLogins,
                    SUM(CASE WHEN l.ActivityName LIKE 'Open %' THEN 1 ELSE 0 END)                           AS PageViews,
                    SUM(CASE WHEN l.ActivityName LIKE 'App %'
                              AND l.ActivityName NOT IN ('App Login', 'App Login Failed') THEN 1 ELSE 0 END) AS AppCalls,
                    SUM(CASE WHEN l.ActivityName NOT LIKE 'Open %' AND l.ActivityName NOT LIKE 'App %'
                              AND l.ActivityName NOT IN ('Login', 'Login Failed', 'Logout') THEN 1 ELSE 0 END) AS Actions,
                    SUM(CASE WHEN l.Remark LIKE '%| Error:%' OR l.Remark LIKE '%| Failed:%'
                              OR (l.Remark LIKE '%Result: ERROR=%' AND l.Remark NOT LIKE '%Result: ERROR=0%')
                             THEN 1 ELSE 0 END)                                                              AS Errors,
                    COUNT(DISTINCT l.UserId)    AS Users,
                    COUNT(DISTINCT l.IPAddress) AS IPs,
                    MIN(l.ActivityDate)         AS FirstActivity,
                    MAX(l.ActivityDate)         AS LastActivity
                FROM ActivityLog l WITH (NOLOCK)
                LEFT JOIN [User] u ON u.Id = l.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up
                WHERE l.ActivityDate >= @FromDate
                  AND l.ActivityDate <  DATEADD(DAY, 1, @ToDate)
                  AND (@UserId   IS NULL OR l.UserId = @UserId)
                  AND (@Activity IS NULL OR l.ActivityName LIKE '%' + @Activity + '%')
                GROUP BY " + group + @"
                ORDER BY " + order;

            using (var c = new SqlConnection(_conn))
            {
                var rows = c.Query<ActivitySummaryRow>(sql, new
                {
                    FromDate = fromDate.Date,
                    ToDate   = toDate.Date,
                    UserId   = userId,
                    Activity = Blank(activity)
                }, commandTimeout: 120).ToList();

                for (int i = 0; i < rows.Count; i++) rows[i].SrNo = i + 1;
                return rows;
            }
        }

        /// <summary>User owning a mobile-app token (User.AppToken), or null.</summary>
        public int? GetUserIdByAppToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            using (var c = new SqlConnection(_conn))
            {
                try
                {
                    // Device sessions (UserAppSession) first — logged-out tokens still name their user
                    int? id = c.QueryFirstOrDefault<int?>(
                        "SELECT TOP 1 UserId FROM UserAppSession WHERE Token = @Token", new { Token = token.Trim() });
                    if (id.HasValue) return id;
                }
                catch (SqlException ex) when (ex.Number == 208) { /* table not created yet */ }

                return c.QueryFirstOrDefault<int?>(
                    "SELECT TOP 1 Id FROM [User] WHERE AppToken = @Token", new { Token = token.Trim() });
            }
        }

        public int? GetUserIdByUsername(string username)
        {
            if (string.IsNullOrWhiteSpace(username)) return null;
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<int?>(
                    "SELECT TOP 1 Id FROM [User] WHERE Username = @Name", new { Name = username.Trim() });
        }

        public List<LookupOption> GetUsers() => UserDisplay.GetUsers();   // "Name - Company - Id"

        private static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static string Cut(string s, int max) =>
            s == null ? null : (s.Length <= max ? s : s.Substring(0, max));
    }
}
