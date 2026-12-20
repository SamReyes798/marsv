using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace MarsV
{
    internal sealed class SiteBlocker
    {
        private const int MaxBytes = 8 * 1024 * 1024;
        private readonly string path;
        private readonly Action refresh;
        private readonly object gate = new object();
        private bool pendingRefresh;

        internal SiteBlocker()
            : this(Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts"), RefreshDns) { }

        internal SiteBlocker(string hostsFile, Action refreshCache)
        {
            path = Path.GetFullPath(hostsFile);
            if (refreshCache == null) throw new ArgumentNullException("refreshCache");
            refresh = refreshCache;
        }

        internal void Apply(IEnumerable<string> domains)
        {
            var targets = HostsSection.Expand(domains);
            lock (gate)
            {
                bool conflict;
                for (int retry = 0; ; retry++)
                {
                    bool committed = false;
                    try
                    {
                        // A scanner may temporarily open hosts without FILE_SHARE_DELETE.
                        // Every retry starts with a fresh snapshot, including any external edits.
                        CheckPath();
                        using (var file = OpenSource())
                        {
                            byte[] original = file == null ? new byte[0] : Read(file);
                            byte[] updated = HostsSection.Render(original, targets, out conflict);
                            if (!Object.ReferenceEquals(original, updated))
                            {
                                if (updated.Length > MaxBytes)
                                    throw new IOException("hosts 文件过大，未更新。");
                                Save(original, updated, file != null, ref committed);
                            }
                        }
                        break;
                    }
                    catch (IOException error)
                    {
                        // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION only. Do not repeat
                        // an already committed replacement after a backup or cleanup error.
                        if (committed || retry >= 5 || (error.HResult != unchecked((int)0x80070020)
                            && error.HResult != unchecked((int)0x80070021))) throw;
                        Thread.Sleep(40 << retry); // 1.24 seconds total
                    }
                    finally { if (committed) pendingRefresh = true; }
                }

                if (pendingRefresh)
                {
                    refresh();
                    pendingRefresh = false;
                }
                if (conflict) throw new IOException("部分域名已由其他 hosts 规则指定，未覆盖这些域名。");
            }
        }

        private void CheckPath()
        {
            const string error = "hosts 路径含链接或目录，未修改。";
            for (var dir = new DirectoryInfo(Path.GetDirectoryName(path)); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(error);
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                    throw new IOException(error);
            }
            catch (FileNotFoundException) { } // Some systems have no hosts file yet.
        }

        private FileStream OpenSource()
        {
            // Refuse competing in-place writes. Sharing DELETE is required by ReplaceFile.
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
            catch (FileNotFoundException) { return null; }
        }

        private static byte[] Read(FileStream file)
        {
            if (file.Length > MaxBytes) throw new IOException("hosts 文件过大，未更新。");
            using (var data = new MemoryStream((int)file.Length))
            {
                file.CopyTo(data);
                return data.ToArray();
            }
        }

        private void Save(byte[] original, byte[] updated, bool hadSource, ref bool committed)
        {
            string stem = path + ".marsv-" + Guid.NewGuid().ToString("N");
            string stage = stem + ".tmp";
            string backup = stem + ".bak";
            bool ownStage = false;
            try
            {
                using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownStage = true;
                    file.Write(updated, 0, updated.Length);
                    file.Flush(true);
                }
                CheckPath();
                if (!hadSource)
                {
                    File.Move(stage, path); // Does not overwrite an intervening creation.
                    committed = true;
                    ownStage = false;
                    return;
                }
                // Also detect editors that save by renaming a new file over the original.
                using (var current = OpenSource())
                {
                    if (current == null || !Read(current).SequenceEqual(original))
                        throw new IOException("hosts 正被其他程序修改，请稍后重试。");
                    try
                    {
                        File.Replace(stage, path, backup);
                        committed = true;
                        ownStage = false;
                    }
                    catch (IOException)
                    {
                        if (!File.Exists(path) && File.Exists(backup)) File.Move(backup, path);
                        throw;
                    }
                }
                if (!File.ReadAllBytes(backup).SequenceEqual(original))
                {
                    // Keep a competing save even if it landed in the last instant.
                    using (var current = OpenSource())
                    {
                        if (current != null && Read(current).SequenceEqual(updated))
                            File.Replace(backup, path, null);
                    }
                    throw new IOException("hosts 同时被其他程序修改，请检查该文件及旁边的备份。");
                }
                File.Delete(backup);
            }
            finally
            {
                if (ownStage) File.Delete(stage);
            }
        }

        private static void RefreshDns()
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), "/flushdns")
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var process = Process.Start(info))
            {
                if (process == null || !process.WaitForExit(5000) || process.ExitCode != 0)
                    throw new IOException("系统 DNS 缓存刷新失败，域名限制可能延迟生效。");
            }
        }
    }
}
