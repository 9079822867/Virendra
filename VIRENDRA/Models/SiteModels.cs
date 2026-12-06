using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    /// <summary>Contact form on the public website (saved to dbo.ContactEnquiry).</summary>
    public class ContactEnquiryModel
    {
        [Required(ErrorMessage = "Please enter your name")]
        [StringLength(100)]
        public string Name { get; set; }

        [Required(ErrorMessage = "Please enter your mobile number")]
        [RegularExpression(@"^[6-9]\d{9}$", ErrorMessage = "Enter a valid 10-digit mobile number")]
        public string Mobile { get; set; }

        [EmailAddress(ErrorMessage = "Enter a valid email")]
        [StringLength(100)]
        public string Email { get; set; }

        [Required(ErrorMessage = "Please choose a topic")]
        [StringLength(50)]
        public string Subject { get; set; }

        [Required(ErrorMessage = "Please write your message")]
        [StringLength(2000, MinimumLength = 10, ErrorMessage = "Message must be 10 to 2000 characters")]
        public string Message { get; set; }

        /// <summary>Hidden honeypot field: real visitors leave it empty, bots fill it.</summary>
        public string Website { get; set; }

        public static readonly string[] Subjects =
        {
            "Become a retailer", "API / reseller account", "Recharge issue", "Payment / wallet", "Other"
        };
    }

    public class ContactEnquiryRow
    {
        public long     Id        { get; set; }
        public string   Name      { get; set; }
        public string   Mobile    { get; set; }
        public string   Email     { get; set; }
        public string   Subject   { get; set; }
        public string   Message   { get; set; }
        public string   IPAddress { get; set; }
        public DateTime AddedDate { get; set; }
        public bool     IsHandled { get; set; }
        public string   HandledBy { get; set; }
        public DateTime? HandledDate { get; set; }
    }

    public class ContactEnquiryListViewModel
    {
        public string Status { get; set; }      // open | handled | all
        public int OpenCount { get; set; }
        public List<ContactEnquiryRow> Items { get; set; } = new List<ContactEnquiryRow>();
    }
}
