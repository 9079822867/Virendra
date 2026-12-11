using System;
using System.Collections.Generic;

namespace VIRENDRA.Models
{
    /// <summary>One circle and the code this vendor uses for it ([CircleCode]).</summary>
    public class VendorCircleCodeRow
    {
        public int CircleId { get; set; }
        public string CircleName { get; set; }
        public string Code { get; set; }
        public string ExtraUrl { get; set; }
        public string ExtraUrlData { get; set; }
    }

    public class VendorCircleCodeViewModel
    {
        public int ApiId { get; set; }
        public string ApiName { get; set; }
        public List<VendorCircleCodeRow> Rows { get; set; } = new List<VendorCircleCodeRow>();
    }

    /// <summary>One vendor KYC / agreement document ([VendorDocument]); the file lives in App_Data.</summary>
    public class VendorDocument
    {
        public const string Folder = "~/App_Data/VendorDocs";

        public static readonly string[] Types =
            { GstDocType, "PAN Card", "Agreement", "Cancelled Cheque", "Company Registration", "Other" };

        /// <summary>The only vendor document that may be a PDF; every other type must be a photo.</summary>
        public const string GstDocType = "GST Certificate";

        public int Id { get; set; }
        public int ApiId { get; set; }
        public string DocType { get; set; }
        public string FilePath { get; set; }   // stored file name only
        public string FileName { get; set; }   // original name, for display
        public string Remark { get; set; }
        public DateTime AddedDate { get; set; }
        public int? AddedById { get; set; }
        public string AddedBy { get; set; }
    }

    /// <summary>One range-wise margin row ([PackageCommRange]); OpFilter/CircleFilter null = all.</summary>
    public class PackageCommRangeRow
    {
        public int Id { get; set; }
        public int PackId { get; set; }
        public string OpFilter { get; set; }
        public string CircleFilter { get; set; }
        public int MinVal { get; set; }
        public int MaxVal { get; set; }
        public decimal CommAmt { get; set; }
        public int AmtTypeId { get; set; } = 5;   // 5 = commission (discount), 4 = surcharge
        public int CommTypeId { get; set; } = 2;  // 2 = percent, 1 = flat
        public string OperatorName { get; set; }
        public string CircleName { get; set; }

        public string MarginText =>
            (AmtTypeId == 4 ? "Surcharge " : "Commission ") +
            (CommTypeId == 1 ? "₹" + CommAmt.ToString("0.####") : CommAmt.ToString("0.####") + "%");
    }

    public class PackageRangeViewModel
    {
        public Package Package { get; set; }
        public List<PackageCommRangeRow> Rows { get; set; } = new List<PackageCommRangeRow>();
        public List<LookupOption> Operators { get; set; } = new List<LookupOption>();
        public List<LookupOption> Circles { get; set; } = new List<LookupOption>();
    }

    /// <summary>One user × operator margin from the user's package (PackageComm).</summary>
    public class UserPackageRow
    {
        public int UserId { get; set; }
        public string UserName { get; set; }
        public string RoleName { get; set; }
        public int? PackageId { get; set; }
        public string PackageName { get; set; }
        public int? OpId { get; set; }
        public string Operator { get; set; }
        public decimal? CommAmt { get; set; }
        public int? AmtTypeId { get; set; }
        public int? CommTypeId { get; set; }
        public bool IsCirclePack { get; set; }
        public int RangeCount { get; set; }

        public string MarginText => CommAmt == null ? "-" :
            (AmtTypeId == 4 ? "Surcharge " : "Commission ") +
            (CommTypeId == 1 ? "₹" + CommAmt.Value.ToString("0.####") : CommAmt.Value.ToString("0.####") + "%");
    }

    public class UserPackageReportViewModel
    {
        public int? UserId { get; set; }
        public int? OpId { get; set; }
        public int? PackageId { get; set; }
        public List<LookupOption> Users { get; set; } = new List<LookupOption>();
        public List<LookupOption> Operators { get; set; } = new List<LookupOption>();
        public List<LookupOption> Packages { get; set; } = new List<LookupOption>();
        public List<UserPackageRow> Rows { get; set; } = new List<UserPackageRow>();
    }

    public class VendorDocumentsViewModel
    {
        public int ApiId { get; set; }
        public string ApiName { get; set; }
        public List<VendorDocument> Items { get; set; } = new List<VendorDocument>();
    }
}
