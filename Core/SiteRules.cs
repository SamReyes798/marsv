using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;

namespace MarsV
{
    internal static class SiteRules
    {
        internal const int MaxSites = 100;
        internal const int MaxMinutes = 1440;
        internal const string InvalidAddress = "网址不正确，请检查后重试。";

        // Only parent input may be a pasted URL. Browser samples and hosts entries
        // must still pass strict hostname validation without any corrections.
        internal static string WebsiteDomain(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            string input = raw.Trim();
            if (input.Any(c => Char.IsWhiteSpace(c) || Char.IsControl(c) || c == '\\')) return null;
            int start = 0;
            foreach (string prefix in new[] { "https://", "http://", "htttp://", "//" })
                if (input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    start = prefix.Length;
                    break;
                }
            int end = input.IndexOfAny(new[] { '/', '?', '#' }, start);
            if (end < 0) end = input.Length;
            if (end <= start || end - start > 512) return null;
            string host = input.Substring(start, end - start);
            int colon = host.IndexOf(':');
            if (colon >= 0)
            {
                string port = host.Substring(colon + 1);
                int n;
                if (port.Length > 5 || !Int32.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out n)
                    || n < 1 || n > 65535) return null;
                host = host.Substring(0, colon);
            }
            string domain = RuleDomain(host);
            if (domain == null) return null;
            // Keep named subdomains such as live.example.com scoped to that site.
            while (domain.StartsWith("www.", StringComparison.Ordinal) && domain.IndexOf('.', 4) >= 0)
                domain = domain.Substring(4);
            return domain;
        }

        // A leading wildcard is another spelling of a parent rule, never a browser hostname.
        internal static string RuleDomain(string raw)
        {
            if (raw == null || raw.Length > 512) return null;
            string domain = raw.Trim();
            if (domain.StartsWith("*.", StringComparison.Ordinal))
            {
                domain = domain.Substring(2);
                if (domain.Length == 0 || Char.IsWhiteSpace(domain[0])) return null;
            }
            return Domain(domain);
        }

        internal static string Domain(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw) || raw.Length > 512) return null;
            string domain = raw.Trim();
            if (domain.EndsWith(".", StringComparison.Ordinal))
                domain = domain.Substring(0, domain.Length - 1);
            if (domain.Length == 0) return null;
            // Use the same ASCII spelling in the UI, the monitor and the system rules.
            try
            {
                if (domain.Any(c => c > 127))
                    domain = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(domain);
            }
            catch (ArgumentException) { return null; }
            domain = domain.ToLowerInvariant();
            if (domain.Length > 253 || domain.IndexOf('.') <= 0) return null;
            string[] labels = domain.Split('.');
            foreach (string label in labels)
            {
                if (label.Length == 0 || label.Length > 63 || label[0] == '-' ||
                    label[label.Length - 1] == '-') return null;
                foreach (char c in label)
                    if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-')
                        return null;
            }
            IPAddress ip;
            if (labels.Last().All(char.IsDigit) || IPAddress.TryParse(domain, out ip)) return null;
            return domain;
        }

        internal static bool NameValid(string name)
        {
            return !String.IsNullOrWhiteSpace(name) && name.Length <= 40 &&
                !name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format);
        }

        internal static bool Contains(string host, string domain)
        {
            return host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
        }

        internal static bool Overlaps(IEnumerable<Site> sites, Site except, string domain)
        {
            return sites.Any(s => s != except && (Contains(s.Domain, domain) || Contains(domain, s.Domain)));
        }

        internal static string Save(List<Site> sites, Request request)
        {
            bool add = request.Action == "add";
            Site site = add ? new Site { Id = Guid.NewGuid().ToString("N") }
                            : sites.Find(s => s.Id == request.Id);
            if (site == null) return "这个网站已不存在。";
            if (add && sites.Count >= MaxSites) return "最多可以设置 100 个网站。";
            string domain = WebsiteDomain(request.Domain);
            if (domain == null) return InvalidAddress;
            string name = (request.Name ?? "").Trim();
            if (name.Length == 0) name = domain.Substring(0, Math.Min(40, domain.Length));
            if (!NameValid(name)) return "请输入 1 至 40 个字符的网站名称。";
            if (Overlaps(sites, site, domain)) return "该域名或其子域已有使用规则。";
            if (request.Minutes < 1 || request.Minutes > MaxMinutes)
                return "每日时长需为 1 至 1440 分钟。";
            if (request.Minutes > MaxMinutes - site.ReservedMinutes)
                return "每日额度和已预存的奖励合计不能超过 1440 分钟。";
            site.Domain = domain;
            site.Name = name;
            site.Minutes = request.Minutes;
            site.Bonus = Math.Min(site.Bonus, MaxMinutes - site.Minutes - site.ReadyMinutes);
            site.ForfeitedSeconds = Math.Min(site.ForfeitedSeconds, (site.Minutes + site.Bonus) * 60);
            // Editing a rule retains consumed time, even when the new limit is lower.
            if (add) sites.Add(site);
            return null;
        }
    }
}
