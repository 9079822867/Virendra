using System;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    /// <summary>[SupportSetting] (Id = 1): support contact shown on the Support page (profile menu).</summary>
    public class SupportSetting
    {
        [Display(Name = "Support email"), StringLength(150), EmailAddress]
        public string Email { get; set; }

        [Display(Name = "Support mobile"), StringLength(20), RegularExpression(@"^\+?[0-9 \-]{8,20}$", ErrorMessage = "Enter a valid phone number.")]
        public string Mobile { get; set; }

        [Display(Name = "WhatsApp number"), StringLength(20), RegularExpression(@"^\+?[0-9 \-]{8,20}$", ErrorMessage = "Enter a valid WhatsApp number.")]
        public string WhatsApp { get; set; }

        [Display(Name = "Support hours"), StringLength(150)]
        public string SupportHours { get; set; }

        [Display(Name = "Note for users"), StringLength(500)]
        public string Note { get; set; }

        public DateTime? UpdatedDate { get; set; }

        /// <summary>False when the SupportSetting table does not exist yet (values come from Web.config).</summary>
        public bool TableReady { get; set; } = true;

        public string MobileLink   => "tel:" + Digits(Mobile, false);
        public string WhatsAppLink => "https://wa.me/" + Digits(WhatsApp, true);

        private static string Digits(string s, bool india)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s ?? string.Empty) if (char.IsDigit(ch)) sb.Append(ch);
            string d = sb.ToString();
            return india && d.Length == 10 ? "91" + d : d;
        }
    }
}
