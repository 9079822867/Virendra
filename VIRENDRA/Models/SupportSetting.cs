using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.RegularExpressions;

namespace VIRENDRA.Models
{
    /// <summary>
    /// [SupportSetting] (Id = 1): support contact shown on the Support page (profile menu).
    /// Mobile and WhatsApp hold one or more numbers separated by commas (client: more than one number).
    /// </summary>
    public class SupportSetting : IValidatableObject
    {
        public const int MaxNumbers = 5;
        private static readonly Regex PhoneRx = new Regex(@"^\+?[0-9 \-]{8,20}$");

        [Display(Name = "Support email"), StringLength(150), EmailAddress]
        public string Email { get; set; }

        /// <summary>Call numbers, comma separated.</summary>
        [Display(Name = "Support call numbers"), StringLength(250)]
        public string Mobile { get; set; }

        /// <summary>WhatsApp numbers, comma separated.</summary>
        [Display(Name = "WhatsApp numbers"), StringLength(250)]
        public string WhatsApp { get; set; }

        [Display(Name = "Support hours"), StringLength(150)]
        public string SupportHours { get; set; }

        [Display(Name = "Note for users"), StringLength(500)]
        public string Note { get; set; }

        public DateTime? UpdatedDate { get; set; }

        /// <summary>False when the SupportSetting table does not exist yet (values come from Web.config).</summary>
        public bool TableReady { get; set; } = true;

        public List<string> MobileList   => Split(Mobile);
        public List<string> WhatsAppList => Split(WhatsApp);

        public static List<string> Split(string s) =>
            (s ?? string.Empty).Split(new[] { ',', ';', '\n', '\r', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();

        public static string Join(IEnumerable<string> numbers)
        {
            var list = (numbers ?? Enumerable.Empty<string>())
                .SelectMany(Split).Distinct().ToList();
            return list.Count == 0 ? null : string.Join(", ", list);
        }

        public static string CallLink(string number)     => "tel:" + Digits(number, false);
        public static string WhatsAppLink(string number) => "https://wa.me/" + Digits(number, true);

        private static string Digits(string s, bool india)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s ?? string.Empty) if (char.IsDigit(ch)) sb.Append(ch);
            string d = sb.ToString();
            return india && d.Length == 10 ? "91" + d : d;
        }

        public IEnumerable<ValidationResult> Validate(ValidationContext context)
        {
            foreach (var (list, name, label) in new[]
            {
                (MobileList, nameof(Mobile), "call"),
                (WhatsAppList, nameof(WhatsApp), "WhatsApp")
            })
            {
                if (list.Count > MaxNumbers)
                    yield return new ValidationResult($"Add at most {MaxNumbers} {label} numbers.", new[] { name });
                foreach (var n in list.Where(n => !PhoneRx.IsMatch(n)))
                    yield return new ValidationResult($"'{n}' is not a valid {label} number.", new[] { name });
            }
        }
    }
}
