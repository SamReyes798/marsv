using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MarsV
{
    internal static class BlockTests
    {
        private static readonly string[] None = new string[0];
        private static readonly string[] Bili = { "bilibili.com", "live.bilibili.com", "BILIBILI.COM." };

        internal static void Run(string tempDirectory)
        {
            string path = Path.Combine(tempDirectory, "hosts-fixture-" + Guid.NewGuid().ToString("N"));
            int changes = 0;
            var blocker = new SiteBlocker(path, delegate { changes++; });
            blocker.Apply(None);
            Check(!File.Exists(path) && changes == 0, "empty set should not create a file");
            blocker.Apply(Bili);
            string rules = File.ReadAllText(path);
            foreach (string name in new[] { "bilibili.com", "www.bilibili.com", "live.bilibili.com", "m.bilibili.com", "b23.tv" })
            {
                Check(rules.Contains("0.0.0.0 " + name + "\r\n"), "missing IPv4 rule");
                Check(rules.Contains(":: " + name + "\r\n"), "missing IPv6 rule");
            }
            Check(!rules.Contains("bilivideo.com"), "avoid shared CDNs");
            var stamp = File.GetLastWriteTimeUtc(path);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                blocker.Apply(Bili.Reverse());
            Check(stamp == File.GetLastWriteTimeUtc(path) && changes == 1, "changed unchanged rules");

            blocker.Apply(None);
            Check(new FileInfo(path).Length == 0 && changes == 2, "empty restore");
            foreach (byte[] bytes in new[] {
                Encoding.Default.GetBytes("# unchanged\n127.0.0.1 test.local\n"),
                Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("# 中文注释\r\n127.0.0.1 test.local")).ToArray(),
                new byte[] { 35, 32, 0xb2, 0xe2, 0xca, 0xd4, 13, 10 }
            })
            {
                File.WriteAllBytes(path, bytes);
                blocker.Apply(Bili);
                blocker.Apply(new[] { "example.org", "example.org" });
                string content = File.ReadAllText(path);
                Check(!content.Contains("bilibili.com") && content.Contains("www.example.org"), "old domain persisted");
                blocker.Apply(None);
                Check(File.ReadAllBytes(path).SequenceEqual(bytes), "round trip must preserve bytes");
            }

            const string custom = "10.11.12.13 alias.example.org Bilibili.COM # 自定义\n";
            File.WriteAllText(path, custom);
            Expect<IOException>(delegate { blocker.Apply(Bili); });
            string partial = File.ReadAllText(path);
            Check(partial.EndsWith(custom, StringComparison.Ordinal) && !partial.Contains("0.0.0.0 bilibili.com")
                && partial.Contains("0.0.0.0 live.bilibili.com"), "existing mapping conflict");
            File.AppendAllText(path, "# written by user");
            blocker.Apply(None);
            Check(File.ReadAllText(path) == custom + "# written by user", "later edits lost");

            foreach (string invalid in new[] {
                "abc.com\n127.0.0.1 line.com", ".site.com", "example.com:80",
                "example.com/#", "127.0.0.1", "*.com", "localhost", "bad..com", null
            })
                Expect<ArgumentException>(delegate { blocker.Apply(new[] { invalid }); });
            Check(File.ReadAllText(path) == custom + "# written by user", "invalid input changed hosts");

            foreach (string broken in new[] {
                "# MarsV / END\n", rules + rules, rules.Substring(0, rules.Length / 2),
                rules.Replace(":: b23.tv", "192.0.2.12 private.example.org"),
                rules.Replace("# MarsV / BEGIN", "# unrelated"), "a\0b"
            })
            {
                File.WriteAllText(path, broken);
                Expect<InvalidDataException>(delegate { blocker.Apply(None); });
                Check(File.ReadAllText(path) == broken, "edited block was discarded");
            }

            File.WriteAllText(path, "# unchanged");
            using (File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                Expect<IOException>(delegate { blocker.Apply(Bili); });
            Check(File.ReadAllText(path) == "# unchanged", "concurrent write not rejected");
            int tries = 0;
            var retry = new SiteBlocker(path, delegate
            {
                if (++tries == 1) throw new IOException("simulated cache failure");
            });
            Expect<IOException>(delegate { retry.Apply(Bili); });
            retry.Apply(Bili);
            retry.Apply(Bili);
            Check(tries == 2, "cache refresh not retried exactly once");
            retry.Apply(None);
            Check(File.ReadAllText(path) == "# unchanged", "cache retry changed file");
            VerifySharedFile(path);
            Check(!Directory.EnumerateFiles(tempDirectory, Path.GetFileName(path) + ".marsv-*").Any(), "stray temp files");
        }

        private static void VerifySharedFile(string path)
        {
            int changes = 0;
            var blocker = new SiteBlocker(path, () => changes++);
            blocker.Apply(Bili);
            // A reader that does not grant delete sharing blocks ReplaceFile even though
            // reading and rendering are successful. Simulate clearing a limit during this scan.
            using (var reader = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Task release = Task.Factory.StartNew(() =>
                {
                    Thread.Sleep(160);
                    reader.Close();
                }, TaskCreationOptions.LongRunning);
                try { blocker.Apply(None); }
                finally { release.Wait(); }
            }
            Check(changes == 2 && File.ReadAllText(path) == "# unchanged", "sharing retry failed to restore hosts");

            // A conflicting editor can commit changes between attempts. Never reuse stale bytes.
            using (var editor = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                Task write = Task.Factory.StartNew(() =>
                {
                    Thread.Sleep(120);
                    byte[] bytes = Encoding.UTF8.GetBytes("\n# concurrent edit");
                    editor.Position = editor.Length;
                    editor.Write(bytes, 0, bytes.Length);
                    editor.Close();
                }, TaskCreationOptions.LongRunning);
                try { blocker.Apply(Bili); }
                finally { write.Wait(); }
            }
            blocker.Apply(None);
            Check(changes == 4 && File.ReadAllText(path) == "# unchanged\n# concurrent edit",
                "retry discarded user edit or duplicated cache refresh");
        }

        private static void Expect<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        private static void Check(bool value, string description)
        {
            if (!value) throw new Exception("hosts: " + description);
        }
    }
}
