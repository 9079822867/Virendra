using System;
using System.Collections.Generic;

namespace VIRENDRA.Models
{
    /// <summary>One row of [ExceptionLog]: an error, counted again each time it repeats while open.</summary>
    public class ExceptionLogEntry
    {
        public long      Id            { get; set; }
        public string    Hash          { get; set; }
        public string    Source        { get; set; }
        public string    ExceptionType { get; set; }
        public string    Message       { get; set; }
        public string    StackTrace    { get; set; }
        public string    Context       { get; set; }
        public string    Url           { get; set; }
        public string    HttpMethod    { get; set; }
        public int?      UserId        { get; set; }
        public string    Username      { get; set; }
        public string    IpAddress     { get; set; }
        public string    UserAgent     { get; set; }
        public int       Occurrences   { get; set; }
        public DateTime  FirstSeen     { get; set; }
        public DateTime  LastSeen      { get; set; }
        public bool      IsResolved    { get; set; }
        public int?      ResolvedById  { get; set; }
        public DateTime? ResolvedDate  { get; set; }

        // Joined for display
        public string    ResolvedBy    { get; set; }

        /// <summary>"System.Data.SqlClient.SqlException" → "SqlException".</summary>
        public string ShortType =>
            string.IsNullOrEmpty(ExceptionType) ? "" : ExceptionType.Substring(ExceptionType.LastIndexOf('.') + 1);
    }

    public class ExceptionLogFilter
    {
        public string    Status   { get; set; } = "open";   // open / resolved / all
        public string    Source   { get; set; }
        public string    Search   { get; set; }
        public int?      UserId   { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate   { get; set; }
    }

    public class ExceptionLogPageViewModel
    {
        public ExceptionLogFilter        Filter      { get; set; } = new ExceptionLogFilter();
        public List<ExceptionLogEntry>   Rows        { get; set; } = new List<ExceptionLogEntry>();
        public int                       OpenCount   { get; set; }
        public int                       TodayCount  { get; set; }
        public int                       MaxRows     { get; set; }
        public List<LookupOption>        Users       { get; set; } = new List<LookupOption>();

        public static readonly string[] Sources = { "Web", "Api", "App", "Code" };
    }
}
