using System;
using System.Collections.Generic;

namespace VIRENDRA.Models
{
    /// <summary>Row of table dbo.ActivityLog (+ UserName joined from [User]).</summary>
    public class ActivityLogEntry
    {
        public long      Id           { get; set; }
        public int?      UserId       { get; set; }
        public string    UserName     { get; set; }
        public string    ActivityName { get; set; }
        public DateTime? ActivityDate { get; set; }
        public string    IPAddress    { get; set; }
        public string    ActivityPage { get; set; }
        public string    Remark       { get; set; }
    }

    /// <summary>One row of the Activity Report summary (grouped by user, activity or date).</summary>
    public class ActivitySummaryRow
    {
        public int       SrNo         { get; set; }
        public int?      UserId       { get; set; }   // group = user
        public string    UserName     { get; set; }
        public string    ActivityName { get; set; }   // group = activity
        public DateTime? Day          { get; set; }   // group = date

        public int Total        { get; set; }
        public int Logins       { get; set; }   // "Login" + "App Login"
        public int FailedLogins { get; set; }   // "Login Failed" + "App Login Failed"
        public int PageViews    { get; set; }   // "Open …"
        public int AppCalls     { get; set; }   // "App …" (mobile API)
        public int Actions      { get; set; }   // everything else (POSTs on the portal)
        public int Errors       { get; set; }   // remark has Error:/Failed: or ERROR≠0
        public int Users        { get; set; }   // distinct users
        public int IPs          { get; set; }   // distinct IP addresses
        public DateTime? FirstActivity { get; set; }
        public DateTime? LastActivity  { get; set; }
    }

    public class ActivityReportViewModel
    {
        /// <summary>user | activity | date</summary>
        public string GroupBy    { get; set; } = "user";
        public DateTime FromDate { get; set; }
        public DateTime ToDate   { get; set; }
        public int?   UserId     { get; set; }
        public string Activity   { get; set; }

        public List<LookupOption>       Users { get; set; } = new List<LookupOption>();
        public List<ActivitySummaryRow> Items { get; set; } = new List<ActivitySummaryRow>();
    }

    public class ActivityLogViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate   { get; set; }
        public int?   UserId     { get; set; }
        public string Activity   { get; set; }
        public string IPAddress  { get; set; }
        public string Search     { get; set; }

        public int Page       { get; set; } = 1;
        public int PageSize   { get; set; } = 100;
        public int TotalCount { get; set; }
        public int TotalPages => TotalCount == 0 ? 1 : (TotalCount + PageSize - 1) / PageSize;

        public List<LookupOption>     Users { get; set; } = new List<LookupOption>();
        public List<ActivityLogEntry> Items { get; set; } = new List<ActivityLogEntry>();
    }
}
