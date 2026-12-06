using System;
using System.Configuration;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Business details shown on the public website (Home, About, Contact, policies), read from
    /// Web.config appSettings "Site:*". Empty values are simply not shown, so nothing made-up
    /// appears on the live site. Payment gateways check that these match the business KYC.
    /// </summary>
    public static class SiteInfo
    {
        private static string Get(string key, string fallback = "") =>
            (ConfigurationManager.AppSettings["Site:" + key] ?? fallback).Trim();

        /// <summary>Brand name in the header, titles and footer.</summary>
        public static string Name      => Get("Name", "VIRENDRA Recharge");
        /// <summary>Registered business / company name used in the policies.</summary>
        public static string LegalName => Get("LegalName", Name);
        public static string Tagline   => Get("Tagline", "Mobile, DTH and postpaid recharge for retailers and resellers");
        public static string Phone     => Get("Phone");
        public static string WhatsApp  => Get("WhatsApp");
        public static string Email     => Get("Email");
        public static string Address   => Get("Address");
        public static string GSTIN     => Get("GSTIN");
        public static string SupportHours => Get("SupportHours", "Monday to Saturday, 10:00 AM to 7:00 PM");
        /// <summary>Android app link (Play Store), shown as a button when set.</summary>
        public static string AppUrl    => Get("AppUrl");
        /// <summary>Date the policies were last changed, e.g. "1 December 2026".</summary>
        public static string PolicyDate => Get("PolicyDate", "1 December 2026");
        /// <summary>Jurisdiction city for the Terms, e.g. "Jaipur, Rajasthan".</summary>
        public static string Jurisdiction => Get("Jurisdiction");

        public static int Year => DateTime.Today.Year;

        public static string PhoneLink    => "tel:" + Digits(Phone);
        public static string WhatsAppLink => "https://wa.me/" + IndiaDigits(WhatsApp);

        private static string Digits(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s ?? string.Empty) if (char.IsDigit(ch) || ch == '+') sb.Append(ch);
            return sb.ToString();
        }

        private static string IndiaDigits(string s)
        {
            string d = Digits(s).TrimStart('+');
            return d.Length == 10 ? "91" + d : d;
        }
    }
}
