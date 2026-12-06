using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using VIRENDRA.Models;

namespace VIRENDRA.Services
{
    /// <summary>Result of the external operator lookup for a mobile number.</summary>
    public class OperatorLookupResult
    {
        public bool   Success      { get; set; }
        public string Message      { get; set; }
        public string OperatorName { get; set; }   // provider's name, e.g. "Airtel"
        public string CircleName   { get; set; }
        public string CircleCode   { get; set; }
        public Circle LocalCircle  { get; set; }   // our Circle row, when it could be matched
    }

    public class PlanLookupResult
    {
        public bool   Success { get; set; }
        public string Message { get; set; }
        public List<PlanCategory> Categories { get; set; } = new List<PlanCategory>();
    }

    /// <summary>
    /// External Plan API (appSettings PlanApiBaseUrl / PlanApiTokenId), shared by the web
    /// Recharge page and the mobile app:
    ///   • FetchOperator — operator + circle of a 10-digit number (/Api/Plan/FetchOperator);
    ///   • BrowsePlans   — prepaid plans of an operator / circle (/App/webservice/BrowsePlan2).
    /// </summary>
    public static class PlanApiService
    {
        private static string BaseUrl =>
            (ConfigurationManager.AppSettings["PlanApiBaseUrl"] ?? "https://onlinerechargeservice.in").TrimEnd('/');

        private static string TokenId => ConfigurationManager.AppSettings["PlanApiTokenId"] ?? string.Empty;

        public static bool IsValidNumber(string number) =>
            !string.IsNullOrEmpty(number) && number.Length == 10 && number.All(char.IsDigit);

        public static OperatorLookupResult FetchOperator(string number, IEnumerable<Circle> localCircles)
        {
            number = (number ?? string.Empty).Trim();
            if (!IsValidNumber(number))
                return new OperatorLookupResult { Message = "Enter a valid 10-digit number." };

            string opName = null, circleName = null, circleCode = null, apiMsg = null;
            try
            {
                string url = BaseUrl + "/Api/Plan/FetchOperator?TokenId=" + Uri.EscapeDataString(TokenId) +
                             "&Number=" + Uri.EscapeDataString(number);

                string raw = HttpGet(url);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    JObject j = JObject.Parse(raw);
                    opName     = (string)j["OperatorName"];
                    circleName = (string)j["CircleName"];
                    circleCode = (string)j["CircleCode"];
                    apiMsg     = (string)j["MESSAGE"];
                }
            }
            catch (Exception ex)
            {
                return new OperatorLookupResult { Message = "Lookup failed: " + ex.Message };
            }

            if (string.IsNullOrWhiteSpace(opName))
                return new OperatorLookupResult { Message = apiMsg ?? "Operator could not be detected." };

            // Map external circle (code first, then name) -> our local Circle row
            var circles = (localCircles ?? Enumerable.Empty<Circle>()).ToList();
            Func<Circle, string> cname = c => c.Name ?? c.CircleName;
            var circle = (!string.IsNullOrWhiteSpace(circleCode)
                            ? circles.FirstOrDefault(c =>
                                string.Equals(c.CircleCode, circleCode, StringComparison.OrdinalIgnoreCase))
                            : null)
                      ?? (!string.IsNullOrWhiteSpace(circleName)
                            ? circles.FirstOrDefault(c =>
                                string.Equals(cname(c), circleName, StringComparison.OrdinalIgnoreCase))
                            : null);

            return new OperatorLookupResult
            {
                Success      = true,
                OperatorName = opName,
                CircleName   = circleName,
                CircleCode   = circleCode,
                LocalCircle  = circle
            };
        }

        public static PlanLookupResult BrowsePlans(string operatorName, string opCode, string circleName)
        {
            // Provider's numeric OpCode: a numeric opCode is passed through, else mapped from the name
            string providerOp = ResolveProviderOpCode(opCode, operatorName);
            if (string.IsNullOrEmpty(providerOp))
                return new PlanLookupResult { Message = "Plans are not available for this operator." };

            // BrowsePlan2 needs the provider's own numeric CircleID
            int circle = ResolveProviderCircleId(circleName);

            var result = new PlanLookupResult();
            try
            {
                string url = BaseUrl + "/App/webservice/BrowsePlan2?OpCode=" + Uri.EscapeDataString(providerOp) +
                             "&CircleID=" + circle;

                JObject root = JObject.Parse(HttpGet(url));

                if ((string)root["STATUS"] != "1" || root["RDATA"] == null)
                    return new PlanLookupResult { Message = "No plans found for this operator/circle." };

                foreach (var cat in root["RDATA"])
                {
                    var pc = new PlanCategory
                    {
                        Name     = (string)cat["name"],
                        FullName = (string)cat["fullName"]
                    };

                    foreach (var p in cat["plans"] ?? new JArray())
                    {
                        var item = new PlanItem
                        {
                            Id           = (long?)   p["id"]           ?? 0,
                            Amount       = (decimal?)p["amount"]       ?? 0,
                            Validity     = (string)  p["validity"],
                            ValidityDays = (int?)    p["validityDays"] ?? 0,
                            Talktime     = (decimal?)p["talktime"]     ?? 0,
                            Benefit      = (string)  p["benefit"],
                            Calls        = (string)  p["calls"],
                            Sms          = (string)  p["sms"],
                            Data         = (string)  p["data"]
                        };

                        if (p["subscriptions"] is JArray subs)
                            foreach (var s in subs)
                            {
                                string nm = (string)s["name"];
                                if (!string.IsNullOrWhiteSpace(nm)) item.Subscriptions.Add(nm);
                            }

                        pc.Plans.Add(item);
                    }

                    if (pc.Plans.Count > 0) result.Categories.Add(pc);
                }
            }
            catch (Exception ex)
            {
                return new PlanLookupResult { Message = "Plan lookup failed: " + ex.Message };
            }

            result.Success = result.Categories.Count > 0;
            result.Message = result.Success ? "SUCCESS" : "No plans found for this operator/circle.";
            return result;
        }

        /// <summary>Maps an operator (numeric code passthrough, else by name) to the provider's numeric OpCode.</summary>
        public static string ResolveProviderOpCode(string opCode, string operatorName)
        {
            if (!string.IsNullOrWhiteSpace(opCode) && opCode.All(char.IsDigit))
                return opCode;

            string n = (operatorName ?? string.Empty).ToLowerInvariant();
            if (n.Contains("airtel"))                                         return "1";
            if (n.Contains("jio"))                                            return "5";
            if (n.Contains("vi") || n.Contains("voda") || n.Contains("idea")) return "6";
            if (n.Contains("bsnl"))                                           return "3";
            return string.Empty;
        }

        // Provider BrowsePlan2 CircleID map, keyed by normalised circle name.
        private static readonly Dictionary<string, int> _circleMap =
            new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "delhi",            10 }, { "delhincr",         10 },
            { "upwest",           97 }, { "upeast",           54 },
            { "punjab",            2 }, { "himachalpradesh",   3 }, { "himanchalpradesh", 3 }, { "himachal", 3 },
            { "haryana",          96 }, { "jammukashmir",     55 },
            { "mumbai",           92 }, { "gujarat",          98 },
            { "madhyapradesh",    93 }, { "kolkata",          31 },
            { "westbengal",       70 }, { "odisha",           53 }, { "orissa", 53 },
            { "assam",            56 }, { "northeast",        15 },
            { "karnataka",         6 }, { "chennai",          40 },
            { "tamilnadu",        94 }, { "kerala",           95 },
            { "andhrapradesh",    49 }, { "bihar",            52 },
            { "maharashtra",      90 }
        };

        /// <summary>Maps a circle display name to the provider's numeric CircleID.</summary>
        public static int ResolveProviderCircleId(string circleName)
        {
            string key = NormalizeCircle(circleName);
            if (key.Length > 0)
            {
                if (_circleMap.TryGetValue(key, out int id)) return id;
                foreach (var kv in _circleMap)
                    if (key.Contains(kv.Key) || kv.Key.Contains(key)) return kv.Value;
            }
            return 10; // valid default (Delhi-NCR) when circle is unknown
        }

        // lowercase, drop standalone "and"/"&", strip non-alphanumerics
        private static string NormalizeCircle(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var sb = new StringBuilder();
            foreach (var token in name.ToLowerInvariant()
                         .Split(new[] { ' ', '-', '_', '.', '&', ',', '/', '(', ')' },
                                StringSplitOptions.RemoveEmptyEntries))
            {
                if (token == "and") continue;
                foreach (char c in token)
                    if (char.IsLetterOrDigit(c)) sb.Append(c);
            }
            return sb.ToString();
        }

        private static string HttpGet(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method    = "GET";
            req.Timeout   = 20000;
            req.UserAgent = "VRecharge/1.0";
            req.Accept    = "application/json";

            using (var res = (HttpWebResponse)req.GetResponse())
            using (var rdr = new StreamReader(res.GetResponseStream() ?? Stream.Null, Encoding.UTF8))
                return rdr.ReadToEnd();
        }
    }
}
