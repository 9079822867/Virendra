using System;
using System.Configuration;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace VIRENDRA.App_Start
{
    /// <summary>
    /// Process-wide TLS settings for outbound HTTPS calls (recharge vendors, plan API, KYC, complaints).
    ///
    /// 1. Forces TLS 1.2 (+ 1.3 where the OS supports it), like the legacy
    ///    <c>ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072</c>.
    /// 2. Validates certificates normally. When a remote certificate fails validation
    ///    ("Could not establish trust relationship for the SSL/TLS secure channel"),
    ///    the host and reason are written to the trace log. The connection is still refused,
    ///    unless the host is listed in appSettings "Ssl:TrustedHosts" (comma-separated), e.g.
    ///    <c>&lt;add key="Ssl:TrustedHosts" value="api.somevendor.in,10.0.0.5" /&gt;</c>.
    ///    Only list hosts you know and whose broken certificate you cannot get fixed.
    /// </summary>
    public static class TlsConfig
    {
        private const SecurityProtocolType Tls13 = (SecurityProtocolType)12288;

        public static void Register()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | Tls13;
            }
            catch (NotSupportedException)
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }

            var trusted = (ConfigurationManager.AppSettings["Ssl:TrustedHosts"] ?? "")
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(h => h.Trim().ToLowerInvariant())
                .ToArray();

            ServicePointManager.ServerCertificateValidationCallback = (sender, cert, chain, errors) =>
            {
                if (errors == SslPolicyErrors.None)
                    return true;

                string host = (sender as HttpWebRequest)?.RequestUri.Host?.ToLowerInvariant() ?? "(unknown)";
                string chainInfo = chain == null ? "" :
                    string.Join("; ", chain.ChainStatus.Select(s => s.Status + ": " + s.StatusInformation.Trim()));
                bool allow = trusted.Contains(host);

                Trace.TraceWarning(
                    "TLS certificate problem for {0}: {1} | subject={2} | expires={3} | chain={4} | {5}",
                    host, errors, cert?.Subject, (cert as X509Certificate2)?.NotAfter, chainInfo,
                    allow ? "ACCEPTED (Ssl:TrustedHosts)" : "REJECTED");

                return allow;
            };
        }
    }
}
