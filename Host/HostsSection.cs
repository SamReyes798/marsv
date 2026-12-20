using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MarsV
{
    // The managed block is ASCII. Single-byte decoding lets comments in the
    // existing file round-trip unchanged even when their encoding is unknown.
    internal static class HostsSection
    {
        private const string Prefix = "# MarsV / ";
        private const string Begin = Prefix + "BEGIN v1 ";
        private const string End = Prefix + "END";
        private const string InvalidSection = "hosts 中的 MarsV 区段不完整或已被编辑。为保留原有内容，本次未写入。";
        private static readonly Encoding Bytes = Encoding.GetEncoding(28591);

        internal static SortedSet<string> Expand(IEnumerable<string> domains)
        {
            if (domains == null) throw new ArgumentNullException("domains");
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string input in domains)
            {
                string host = SiteRules.Domain(input);
                if (host == null) throw new ArgumentException("拦截名单中有无效域名。");
                names.Add(host);
                if (host.Length <= 249 && !host.StartsWith("www.", StringComparison.Ordinal))
                    names.Add("www." + host);
                if (host.Length <= 251 && !host.StartsWith("m.", StringComparison.Ordinal))
                    names.Add("m." + host);

                if (host == "bilibili.com")
                {
                    foreach (string sub in new[] { "live", "space", "t", "player", "search", "api",
                        "api.live", "bangumi", "game", "manga", "read", "app" })
                        names.Add(sub + ".bilibili.com");
                    names.Add("b23.tv");
                    names.Add("www.b23.tv");
                }
            }
            return names;
        }

        internal static byte[] Render(byte[] source, SortedSet<string> names, out bool conflict)
        {
            int offset = source.Length >= 3 && source[0] == 0xef && source[1] == 0xbb && source[2] == 0xbf ? 3 : 0;
            string text = Bytes.GetString(source, offset, source.Length - offset);
            if (text.IndexOf('\0') >= 0 || text.StartsWith("\u00ff\u00fe", StringComparison.Ordinal)
                || text.StartsWith("\u00fe\u00ff", StringComparison.Ordinal))
                throw new InvalidDataException("hosts 不是受支持的纯文本格式，未修改。");

            string outside = WithoutSection(text);
            var targets = new SortedSet<string>(names, StringComparer.Ordinal);
            conflict = ExcludeConflicts(outside, targets);
            string section = "";
            if (targets.Count != 0)
            {
                var rules = new StringBuilder();
                foreach (string name in targets)
                    rules.Append("0.0.0.0 ").Append(name).Append("\r\n:: ").Append(name).Append("\r\n");
                string body = rules.ToString();
                section = Begin + Fingerprint(body) + "\r\n" + body + End + "\r\n";
            }
            string result = section + outside;
            if (text == result) return source;
            return Bytes.GetBytes(offset == 0 ? result : "\u00ef\u00bb\u00bf" + result);
        }

        private static bool ExcludeConflicts(string text, SortedSet<string> targets)
        {
            if (targets.Count == 0) return false;
            bool conflict = false;
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int comment = line.IndexOf('#');
                    if (comment >= 0) line = line.Substring(0, comment);
                    string[] tokens = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length < 2 || tokens[0] == "0.0.0.0" || tokens[0] == "::") continue;
                    for (int i = 1; i < tokens.Length; i++)
                        if (targets.Remove(tokens[i].TrimEnd('.').ToLowerInvariant())) conflict = true;
                }
            }
            return conflict;
        }

        // A checksum guards against deleting user edits between our markers.
        private static string Fingerprint(string body)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Bytes.GetBytes(body.Replace("\r\n", "\n"))));
        }

        private static string WithoutSection(string text)
        {
            int start = text.IndexOf(Prefix, StringComparison.Ordinal);
            if (start < 0) return text;
            int headerEnd = text.IndexOf('\n', start);
            int end = text.IndexOf(Prefix, start + Prefix.Length, StringComparison.Ordinal);
            if ((start > 0 && text[start - 1] != '\n') || headerEnd < 0 || end <= headerEnd
                || text[end - 1] != '\n' || text.IndexOf(Prefix, end + Prefix.Length, StringComparison.Ordinal) >= 0)
                throw new InvalidDataException(InvalidSection);

            int after = text.IndexOf('\n', end);
            after = after < 0 ? text.Length : after + 1;
            string first = text.Substring(start, headerEnd - start).TrimEnd('\r');
            string body = text.Substring(headerEnd + 1, end - headerEnd - 1);
            string last = text.Substring(end, after - end).TrimEnd('\r', '\n');
            if (last != End || first != Begin + Fingerprint(body))
                throw new InvalidDataException(InvalidSection);
            return text.Remove(start, after - start);
        }
    }
}
