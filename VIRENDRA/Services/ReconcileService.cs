using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Services
{
    /// <summary>
    /// Client change #7: compare our recharges with a vendor's statement.
    /// The admin uploads the vendor's report as CSV (Excel: File > Save As > CSV); columns are found by
    /// their header names. Each vendor row is matched to our recharge by the vendor's txn id (our ApiTxnId),
    /// else by our reference sent to the vendor (OurRefTxnId / TxnId), else by number + amount.
    /// </summary>
    public static class ReconcileService
    {
        private static readonly string[] VendorTxnHeads = { "vendor txn", "api txn", "txn id", "transaction id", "txnid", "order id", "operator id", "id" };
        private static readonly string[] OurRefHeads    = { "client ref", "client txn", "agent id", "request id", "reqid", "our ref", "ref id", "refid", "reference", "partner ref", "member ref" };
        private static readonly string[] NumberHeads    = { "mobile", "number", "customer", "account", "msisdn", "subscriber", "consumer" };
        private static readonly string[] AmountHeads    = { "amount", "amt", "value" };
        private static readonly string[] StatusHeads    = { "status", "state", "result" };

        public static ReconcileResult Run(int apiId, DateTime from, DateTime to, Stream csv)
        {
            var result = new ReconcileResult();
            List<string[]> rows = ReadCsv(csv);
            if (rows.Count < 2) { result.Error = "The file has no data rows. Upload the vendor's report saved as CSV."; return result; }

            string[] head = rows[0].Select(h => (h ?? "").Trim().ToLowerInvariant()).ToArray();
            int cStatus = Find(head, StatusHeads), cAmount = Find(head, AmountHeads), cNumber = Find(head, NumberHeads);
            int cOurRef = Find(head, OurRefHeads);
            int cVendor = Find(head, VendorTxnHeads, exclude: new[] { cOurRef });
            result.Columns = string.Format("vendor txn id: {0}, our ref: {1}, number: {2}, amount: {3}, status: {4}",
                Col(rows[0], cVendor), Col(rows[0], cOurRef), Col(rows[0], cNumber), Col(rows[0], cAmount), Col(rows[0], cStatus));
            if (cStatus < 0 || (cVendor < 0 && cOurRef < 0 && cNumber < 0))
            {
                result.Error = "Could not find the columns. The first row must have headers such as Txn Id / Ref Id / Mobile / Amount / Status. Found: " + string.Join(", ", rows[0]);
                return result;
            }

            List<OurRecharge> ours = LoadOurs(apiId, from, to);
            var byApiTxn = ours.Where(o => !string.IsNullOrWhiteSpace(o.ApiTxnId)).GroupBy(o => o.ApiTxnId.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var byRef = new Dictionary<string, OurRecharge>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in ours)
            {
                foreach (var k in new[] { o.OurRefTxnId, o.TxnId, o.Id.ToString() })
                    if (!string.IsNullOrWhiteSpace(k) && !byRef.ContainsKey(k.Trim())) byRef[k.Trim()] = o;
            }
            var used = new HashSet<long>();

            foreach (var r in rows.Skip(1))
            {
                if (r.All(string.IsNullOrWhiteSpace)) continue;
                var line = new ReconcileLine
                {
                    VendorTxnId  = Cell(r, cVendor),
                    VendorRef    = Cell(r, cOurRef),
                    Number       = Cell(r, cNumber),
                    VendorAmount = ParseAmount(Cell(r, cAmount)),
                    VendorStatusRaw = Cell(r, cStatus)
                };
                line.VendorStatus = NormalizeStatus(line.VendorStatusRaw);

                OurRecharge o = null;
                if (line.VendorTxnId != null) byApiTxn.TryGetValue(line.VendorTxnId, out o);
                if (o == null && line.VendorRef != null) byRef.TryGetValue(line.VendorRef, out o);
                if (o == null && line.VendorTxnId != null) byRef.TryGetValue(line.VendorTxnId, out o);
                if (o == null && line.Number != null && line.VendorAmount.HasValue)
                    o = ours.FirstOrDefault(x => !used.Contains(x.Id) && x.CustomerNo == line.Number && x.Amount == line.VendorAmount.Value);

                if (o == null) { line.Result = "Not in our system"; result.Lines.Add(line); continue; }

                used.Add(o.Id);
                line.RecId = o.Id; line.OurStatus = o.Status; line.OurAmount = o.Amount; line.Date = o.RequestTime;
                if (line.Number == null) line.Number = o.CustomerNo;

                if (line.VendorAmount.HasValue && line.VendorAmount.Value != o.Amount) line.Result = "Amount mismatch";
                else if (line.VendorStatus != null && line.VendorStatus != o.Status) line.Result = "Status mismatch";
                else line.Result = "Matched";
                result.Lines.Add(line);
            }

            // Ours sent to this vendor but missing from their report
            foreach (var o in ours.Where(x => !used.Contains(x.Id)))
                result.Lines.Add(new ReconcileLine
                {
                    RecId = o.Id, Date = o.RequestTime, Number = o.CustomerNo, OurAmount = o.Amount, OurStatus = o.Status,
                    VendorTxnId = o.ApiTxnId, Result = "Not in vendor report"
                });

            result.OurCount = ours.Count;
            result.VendorCount = rows.Count - 1;
            return result;
        }

        private class OurRecharge
        {
            public long Id { get; set; }
            public string OurRefTxnId { get; set; }
            public string TxnId { get; set; }
            public string ApiTxnId { get; set; }
            public string CustomerNo { get; set; }
            public decimal Amount { get; set; }
            public string Status { get; set; }
            public DateTime RequestTime { get; set; }
        }

        private static List<OurRecharge> LoadOurs(int apiId, DateTime from, DateTime to)
        {
            string cs = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
            using (var c = new SqlConnection(cs))
                return c.Query<OurRecharge>(@"
                    SELECT r.Id, r.OurRefTxnId, CAST(r.TxnId AS VARCHAR(50)) AS TxnId, r.ApiTxnId, r.CustomerNo, r.Amount,
                           CASE r.StatusId WHEN 1 THEN 'Success' WHEN 3 THEN 'Pending' WHEN 5 THEN 'Pending' ELSE 'Failed' END AS Status,
                           r.RequestTime
                    FROM Recharge r WITH (NOLOCK)
                    WHERE r.ApiId = @ApiId AND r.RequestTime >= @From AND r.RequestTime < DATEADD(DAY, 1, @To)",
                    new { ApiId = apiId, From = from.Date, To = to.Date }, commandTimeout: 120).ToList();
        }

        public static string NormalizeStatus(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().ToLowerInvariant();
            if (s == "1" || s.StartsWith("success") || s == "done" || s == "completed" || s == "s") return "Success";
            if (s == "2" || s.StartsWith("fail") || s.Contains("refund") || s.Contains("revers") || s == "f" || s.Contains("reject")) return "Failed";
            if (s == "3" || s.Contains("pend") || s.Contains("process") || s.Contains("accept") || s.Contains("progress") || s == "p") return "Pending";
            return null;
        }

        private static decimal? ParseAmount(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Replace("₹", "").Replace(",", "").Replace("Rs.", "").Replace("Rs", "").Trim();
            return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : (decimal?)null;
        }

        private static int Find(string[] head, string[] keys, int[] exclude = null)
        {
            foreach (var k in keys)
                for (int i = 0; i < head.Length; i++)
                    if ((exclude == null || !exclude.Contains(i)) && head[i].Contains(k)) return i;
            return -1;
        }

        private static string Col(string[] head, int i) => i >= 0 && i < head.Length ? "\"" + head[i] + "\"" : "-";

        private static string Cell(string[] r, int i)
        {
            if (i < 0 || i >= r.Length) return null;
            string v = (r[i] ?? "").Trim().Trim('\'');   // Excel sometimes keeps a leading ' on long numbers
            return v.Length == 0 ? null : v;
        }

        /// <summary>Small CSV reader: commas or semicolons/tabs, quoted fields, "" escapes, CRLF.</summary>
        public static List<string[]> ReadCsv(Stream stream)
        {
            string text;
            using (var sr = new StreamReader(stream, Encoding.UTF8, true)) text = sr.ReadToEnd();
            string firstLine = text.Split('\n').FirstOrDefault() ?? "";
            char sep = firstLine.Count(ch => ch == ',') >= Math.Max(firstLine.Count(ch => ch == ';'), firstLine.Count(ch => ch == '\t')) ? ','
                     : firstLine.Count(ch => ch == ';') >= firstLine.Count(ch => ch == '\t') ? ';' : '\t';

            var rows = new List<string[]>();
            var row = new List<string>();
            var sb = new StringBuilder();
            bool inQ = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (inQ)
                {
                    if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (ch == '"') inQ = false;
                    else sb.Append(ch);
                }
                else if (ch == '"') inQ = true;
                else if (ch == sep) { row.Add(sb.ToString()); sb.Clear(); }
                else if (ch == '\n') { row.Add(sb.ToString()); sb.Clear(); rows.Add(row.ToArray()); row.Clear(); }
                else if (ch != '\r') sb.Append(ch);
            }
            if (sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
            return rows;
        }
    }
}
