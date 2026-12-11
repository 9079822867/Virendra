using System;
using System.Text;

namespace VIRENDRA.Infrastructure
{
    /// <summary>Indian-style amount in words for invoices: "Rupees One Lakh Twenty Three Thousand ... and Fifty Paise Only".</summary>
    public static class AmountInWords
    {
        private static readonly string[] Ones =
        {
            "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten",
            "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
        };
        private static readonly string[] Tens =
            { "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety" };

        public static string Rupees(decimal amount)
        {
            amount = Math.Round(Math.Abs(amount), 2);
            long rupees = (long)Math.Floor(amount);
            int paise   = (int)Math.Round((amount - rupees) * 100);

            string words = rupees == 0 ? "Zero" : Words(rupees);
            string result = "Rupees " + words;
            if (paise > 0) result += " and " + TwoDigits(paise) + " Paise";
            return result + " Only";
        }

        /// <summary>Short form for lists and forms: "Twenty Rupees Only", "One Lakh Rupees and Fifty Paise Only".</summary>
        public static string Short(decimal amount)
        {
            amount = Math.Round(Math.Abs(amount), 2);
            long rupees = (long)Math.Floor(amount);
            int paise   = (int)Math.Round((amount - rupees) * 100);

            string result = (rupees == 0 ? "Zero" : Words(rupees)) + (rupees == 1 ? " Rupee" : " Rupees");
            if (paise > 0) result += " and " + TwoDigits(paise) + " Paise";
            return result + " Only";
        }

        private static string Words(long n)
        {
            var sb = new StringBuilder();
            Part(sb, n / 10000000, "Crore");   n %= 10000000;
            Part(sb, n / 100000,   "Lakh");    n %= 100000;
            Part(sb, n / 1000,     "Thousand"); n %= 1000;
            Part(sb, n / 100,      "Hundred"); n %= 100;
            if (n > 0) sb.Append(TwoDigits((int)n)).Append(' ');
            return sb.ToString().Trim();
        }

        private static void Part(StringBuilder sb, long n, string unit)
        {
            if (n <= 0) return;
            sb.Append(n >= 100 ? Words(n) : TwoDigits((int)n)).Append(' ').Append(unit).Append(' ');
        }

        private static string TwoDigits(int n) =>
            n < 20 ? Ones[n] : (Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : ""));
    }
}
