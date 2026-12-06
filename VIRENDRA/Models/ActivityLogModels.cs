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
