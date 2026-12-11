using System;
using System.Collections.Generic;
using System.Linq;

namespace VIRENDRA.Models
{
    /// <summary>One vendor-report row (or one of our recharges missing from it) after matching.</summary>
    public class ReconcileLine
    {
        public string    Result          { get; set; }   // Matched / Status mismatch / Amount mismatch / Not in our system / Not in vendor report
        public long?     RecId           { get; set; }
        public DateTime? Date            { get; set; }
        public string    Number          { get; set; }
        public string    VendorTxnId     { get; set; }
        public string    VendorRef       { get; set; }
        public decimal?  OurAmount       { get; set; }
        public decimal?  VendorAmount    { get; set; }
        public string    OurStatus       { get; set; }
        public string    VendorStatus    { get; set; }   // normalised: Success / Failed / Pending
        public string    VendorStatusRaw { get; set; }
    }

    public class ReconcileResult
    {
        public string Error   { get; set; }
        public string Columns { get; set; }   // which file columns were used
        public int OurCount    { get; set; }
        public int VendorCount { get; set; }
        public List<ReconcileLine> Lines { get; set; } = new List<ReconcileLine>();

        public int Count(string result) => Lines.Count(l => l.Result == result);
    }

    public class ReconcileViewModel
    {
        public int?     ApiId    { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime ToDate   { get; set; }
        public string   Show     { get; set; }   // result filter; null = differences only
        public List<LookupItem> Vendors { get; set; } = new List<LookupItem>();
        public ReconcileResult Result { get; set; }
    }
}
