using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    /// <summary>[InvoiceSetting] row 1: seller details on customer invoices (Setup › Invoice Settings).</summary>
    public class InvoiceSetting
    {
        public int Id { get; set; } = 1;

        [StringLength(200)] [Display(Name = "Company / legal name")]
        public string CompanyName { get; set; }

        [RegularExpression(@"^[0-9]{2}[A-Za-z]{5}[0-9]{4}[A-Za-z][0-9A-Za-z]Z[0-9A-Za-z]$", ErrorMessage = "Enter a valid 15-character GSTIN")]
        public string GSTIN { get; set; }

        [RegularExpression(@"^[A-Za-z]{5}[0-9]{4}[A-Za-z]$", ErrorMessage = "Enter a valid PAN")]
        public string PAN { get; set; }

        [StringLength(500)]
        public string Address { get; set; }

        [StringLength(100)] [Display(Name = "State")]
        public string StateName { get; set; }

        [RegularExpression(@"^\d{2}$", ErrorMessage = "2-digit state code, e.g. 08")] [Display(Name = "State code")]
        public string StateCode { get; set; }

        [StringLength(30)]
        public string Phone { get; set; }

        [EmailAddress] [StringLength(150)]
        public string Email { get; set; }

        [StringLength(10)] [Display(Name = "SAC / HSN code")]
        public string SacCode { get; set; }

        [StringLength(200)] [Display(Name = "Item description")]
        public string ItemName { get; set; }

        [Range(0, 28)] [Display(Name = "GST rate %")]
        public decimal GstRate { get; set; } = 18;

        [Required] [RegularExpression(@"^[A-Za-z0-9]{1,6}$", ErrorMessage = "1-6 letters/digits (GST invoice no. max 16 chars)")]
        [Display(Name = "Invoice prefix")]
        public string InvoicePrefix { get; set; } = "INV";

        [StringLength(500)] [Display(Name = "Bank details")]
        public string BankDetails { get; set; }

        [StringLength(1000)] [Display(Name = "Terms / note")]
        public string Terms { get; set; }

        public DateTime? UpdatedDate { get; set; }
        public int? UpdatedById { get; set; }

        /// <summary>State code used for CGST+SGST vs IGST: StateCode, else the GSTIN's first 2 digits.</summary>
        public string SellerStateCode =>
            !string.IsNullOrWhiteSpace(StateCode) ? StateCode.Trim()
            : (GSTIN ?? "").Length >= 2 ? GSTIN.Substring(0, 2) : null;

        public bool IsComplete => !string.IsNullOrWhiteSpace(CompanyName) && !string.IsNullOrWhiteSpace(GSTIN);
    }

    /// <summary>[CustomerInvoice]: one GST invoice per customer per billed month.</summary>
    public class CustomerInvoice
    {
        public int      Id             { get; set; }
        public string   InvoiceNo      { get; set; }
        public int      UserId         { get; set; }
        public DateTime InvMonth       { get; set; }
        public DateTime InvoiceDate    { get; set; }
        public decimal  GrossAmount    { get; set; }
        public decimal  TaxableAmount  { get; set; }
        public decimal  GstRate        { get; set; }
        public decimal  CGST           { get; set; }
        public decimal  SGST           { get; set; }
        public decimal  IGST           { get; set; }
        public decimal  TotalAmount    { get; set; }
        public int      LoadCount      { get; set; }
        public string   BuyerName      { get; set; }
        public string   BuyerGSTIN     { get; set; }
        public string   BuyerAddress   { get; set; }
        public string   BuyerStateCode { get; set; }
        public bool     IsCancelled    { get; set; }
        public DateTime AddedDate      { get; set; }

        // list queries
        public string UserName { get; set; }
    }

    /// <summary>A customer's wallet billing for one month, with its invoice when issued.</summary>
    public class BillingMonth
    {
        public int      UserId     { get; set; }
        public string   UserName   { get; set; }
        public string   GSTNumber  { get; set; }
        public DateTime InvMonth   { get; set; }
        public decimal  Billing    { get; set; }
        public int      LoadCount  { get; set; }
        public int?     InvoiceId  { get; set; }
        public string   InvoiceNo  { get; set; }
        public decimal? InvoiceTotal { get; set; }

        /// <summary>Invoices are issued only for months that are over.</summary>
        public bool MonthClosed => InvMonth < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    }

    public class CustomerInvoicePageViewModel
    {
        public string GSTNumber { get; set; }
        public List<BillingMonth> Months { get; set; } = new List<BillingMonth>();
    }

    public class AdminCustomerInvoiceViewModel
    {
        public DateTime Month { get; set; }
        public int? UserId { get; set; }
        public List<BillingMonth> Rows { get; set; } = new List<BillingMonth>();
        public bool SettingsComplete { get; set; }
    }

    /// <summary>Printable invoice: the frozen invoice plus seller settings.</summary>
    public class InvoicePrintViewModel
    {
        public CustomerInvoice Invoice { get; set; }
        public InvoiceSetting  Seller  { get; set; }
        public string AmountInWords { get; set; }
        public bool AutoPrint { get; set; }
    }

    /// <summary>[VendorInvoice]: a vendor's purchase invoice file uploaded by admin.</summary>
    public class VendorInvoice
    {
        public int       Id            { get; set; }
        public int       ApiId         { get; set; }
        public DateTime  InvMonth      { get; set; }
        public string    InvoiceNo     { get; set; }
        public DateTime? InvoiceDate   { get; set; }
        public decimal?  TaxableAmount { get; set; }
        public decimal?  GstAmount     { get; set; }
        public decimal?  TotalAmount   { get; set; }
        public string    FileName      { get; set; }
        public string    OriginalName  { get; set; }
        public string    Remark        { get; set; }
        public DateTime  AddedDate     { get; set; }
        public int?      AddedById     { get; set; }

        // list queries
        public string VendorName { get; set; }
        public string AddedBy    { get; set; }
    }

    public class VendorInvoicePageViewModel
    {
        public DateTime Month { get; set; }
        public int? ApiId { get; set; }
        public List<VendorInvoice> Items { get; set; } = new List<VendorInvoice>();
        /// <summary>Every vendor, with how many invoices it has for the month (0 = missing).</summary>
        public List<VendorMonthStatus> Vendors { get; set; } = new List<VendorMonthStatus>();
    }

    public class VendorMonthStatus
    {
        public int     ApiId      { get; set; }
        public string  VendorName { get; set; }
        public bool    IsActive   { get; set; }
        public int     Files      { get; set; }
        public decimal Total      { get; set; }
    }
}
