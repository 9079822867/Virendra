using System;
using System.Linq;
using System.Net;
using System.Web;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// The caller's real IP, used for the API IP whitelist, rate limiting and logs.
    /// Forwarding headers are only believed when the connection itself comes from a proxy we trust:
    ///   - CF-Connecting-IP only from a Cloudflare edge address,
    ///   - X-Forwarded-For only from this machine / a private network (a local reverse proxy).
    /// Anyone else could simply send those headers to pose as a whitelisted IP.
    /// </summary>
    public static class ClientAddress
    {
        // https://www.cloudflare.com/ips/ (IPv4 + IPv6)
        private static readonly string[] CloudflareRanges =
        {
            "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18",
            "108.162.192.0/18", "190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17",
            "162.158.0.0/15", "104.16.0.0/13", "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
            "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32",
            "2a06:98c0::/29", "2c0f:f248::/32"
        };

        public static string Get(HttpRequest request) =>
            request == null ? string.Empty : Get(new HttpRequestWrapper(request));

        public static string Get(HttpRequestBase request)
        {
            if (request == null) return string.Empty;
            string socket = request.UserHostAddress ?? string.Empty;

            if (!IPAddress.TryParse(socket, out IPAddress remote)) return socket;
            if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();

            if (IsCloudflare(remote))
            {
                string cf = request.Headers["CF-Connecting-IP"];
                if (IPAddress.TryParse((cf ?? "").Trim(), out _)) return cf.Trim();
            }
            else if (IsLocalOrPrivate(remote))
            {
                // Right-most entry is the one our own proxy added
                string fwd = request.Headers["X-Forwarded-For"];
                string last = (fwd ?? "").Split(',').Select(s => s.Trim()).LastOrDefault(s => s.Length > 0);
                if (IPAddress.TryParse(last ?? "", out _)) return last;
            }
            return remote.ToString();
        }

        /// <summary>The current request's caller IP (for code without a request object at hand).</summary>
        public static string Current() => Get(HttpContext.Current?.Request);

        private static bool IsCloudflare(IPAddress ip) => CloudflareRanges.Any(r => InRange(ip, r));

        private static bool IsLocalOrPrivate(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip)) return true;
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
            return (b[0] & 0xFE) == 0xFC;   // IPv6 unique-local fc00::/7
        }

        internal static bool InRange(IPAddress ip, string cidr)
        {
            string[] parts = cidr.Split('/');
            if (!IPAddress.TryParse(parts[0], out IPAddress net)) return false;
            byte[] a = ip.GetAddressBytes(), n = net.GetAddressBytes();
            if (a.Length != n.Length) return false;

            int bits = int.Parse(parts[1]);
            for (int i = 0; i < a.Length && bits > 0; i++, bits -= 8)
            {
                int mask = bits >= 8 ? 0xFF : (0xFF << (8 - bits)) & 0xFF;
                if ((a[i] & mask) != (n[i] & mask)) return false;
            }
            return true;
        }
    }
}
