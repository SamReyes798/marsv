using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;

namespace MarsV
{
    // Supplementary control for a page the observer has already identified as blocked.
    // Windows publishes an app ID and media metadata, not a browser tab identity.
    internal static class MediaPause
    {
        private static readonly object Gate = new object();
        private static readonly Stopwatch SinceRequest = new Stopwatch();
        private static bool pending;
        private const int DeadlineMs = 650;

        internal static void Request(string browserProcessName, string windowTitle, string domain,
            Func<bool> stillValid = null)
        {
            string browser = BrowserName(browserProcessName);
            string host = SiteRules.Domain(domain);
            if (browser == null || host == null || String.IsNullOrWhiteSpace(windowTitle)) return;

            lock (Gate)
            {
                // Drop overlapping or rapid repeated samples. Never queue a stale pause.
                if (pending || (SinceRequest.IsRunning && SinceRequest.ElapsedMilliseconds < 450)) return;
                pending = true;
                SinceRequest.Restart();
            }
            try
            {
                var age = Stopwatch.StartNew();
                Task.Run(delegate
                {
                    try { PauseMatching(WindowsSessions(age), browser, windowTitle, host, age, stillValid); }
                    catch (Exception)
                    {
                        // Older Windows builds, denied access, closed sessions and timeouts are harmless.
                        // Neither the page title nor media metadata is logged or sent to the service.
                    }
                    finally { lock (Gate) pending = false; }
                });
            }
            catch (Exception) { lock (Gate) pending = false; }
        }

        internal interface ISession
        {
            string Source { get; }
            bool CanPause { get; }
            string Title { get; }
            void Pause();
        }

        internal static void PauseMatching(IEnumerable<ISession> sessions, string browser, string windowTitle,
            string host, Stopwatch age, Func<bool> stillValid = null)
        {
            bool bilibili = SiteRules.Contains(host, "bilibili.com");
            string page = PageCaption(browser, windowTitle);
            if (bilibili) page = StripBrand(page);
            if (page.Length < 3) return;

            ISession match = null;
            string original = null;
            foreach (var session in sessions)
            {
                if (age.ElapsedMilliseconds >= DeadlineMs) return;
                // Do not even request metadata from other players or other browsers.
                if (!SameBrowser(browser, session.Source) || !session.CanPause) continue;
                string media = Clean(session.Title);
                if (page != (bilibili ? StripBrand(media) : media)) continue;
                if (match != null) return;
                match = session;
                original = media;
            }
            // A browser can replace the active media behind the same session as tabs change.
            if (match == null || !SameBrowser(browser, match.Source) || Clean(match.Title) != original
                || !match.CanPause || age.ElapsedMilliseconds >= DeadlineMs) return;
            // The parent may have granted more time during asynchronous metadata retrieval.
            if (stillValid != null && !stillValid()) return;
            if (age.ElapsedMilliseconds < DeadlineMs) match.Pause();
        }

        private static string BrowserName(string process)
        {
            if (String.IsNullOrWhiteSpace(process)) return null;
            string browser = process.ToLowerInvariant();
            if (browser.EndsWith(".exe", StringComparison.Ordinal)) browser = browser.Substring(0, browser.Length - 4);
            switch (browser)
            {
                case "chrome": case "msedge": case "firefox": case "chromium":
                case "opera": case "brave": case "vivaldi": case "360se": case "360chrome":
                case "360chromex": case "qqbrowser": case "sogouexplorer": case "centbrowser":
                    return browser;
                default: return null;
            }
        }

        private static bool SameBrowser(string browser, string source)
        {
            if (String.IsNullOrEmpty(source)) return false;
            if (browser == BrowserName(source)) return true;
            string id = source.ToLowerInvariant();
            if (browser == "chrome") return id == "google.chrome" || id.EndsWith(@"\google\chrome\application\chrome.exe", StringComparison.Ordinal);
            if (browser == "msedge") return id == "microsoft.edge" || id.EndsWith(@"\microsoft\edge\application\msedge.exe", StringComparison.Ordinal);
            return browser == "firefox" && (id == "mozilla.firefox" || id.EndsWith(@"\mozilla firefox\firefox.exe", StringComparison.Ordinal));
        }

        private static string Clean(string title)
        {
            if (String.IsNullOrWhiteSpace(title) || title.Length > 2048) return "";
            return title.Trim();
        }

        // Only strip a known suffix at the end of a matching browser's window title.
        // An arbitrary profile name can also be part of the page title. Keep it intact.
        private const RegexOptions CaptionOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex EdgeSuffix = new Regex(
            @"(?: - (?:个人|Personal|工作|Work|(?:用户配置|Profile) [1-9][0-9]{0,3}))?" +
            @"(?: - InPrivate)? - Microsoft\u200b? Edge(?: InPrivate| - InPrivate| \(InPrivate\)|（InPrivate）)?\z",
            CaptionOptions);
        private static readonly Regex ChromeSuffix = new Regex(
            @"(?: - (?:个人资料|用户配置|Profile|Person) [1-9][0-9]{0,3})?" +
            @"(?: - (?:Incognito|无痕模式|无痕式))? - Google Chrome" +
            @"(?: \(Incognito\)| - Incognito| Incognito|（无痕式）|（无痕模式）| - 无痕模式)?\z",
            CaptionOptions);
        private static readonly Regex TabCount = new Regex(
            @"(?: ?和另外 [1-9][0-9]{0,3} 个(?:页面|标签页)| and (?:1 (?:more|other) (?:page|tab)" +
            @"|(?:[2-9]|[1-9][0-9]{1,3}) (?:more|other) (?:pages|tabs)))\z", CaptionOptions);

        internal static string PageCaption(string browser, string windowTitle)
        {
            string title = Clean(windowTitle);
            browser = BrowserName(browser);
            switch (browser)
            {
                case "chrome":
                case "msedge":
                    Match suffix = (browser == "chrome" ? ChromeSuffix : EdgeSuffix).Match(title);
                    if (!suffix.Success) return title;
                    return TabCount.Replace(title.Substring(0, suffix.Index), "").TrimEnd();
                case "firefox": return TrimSuffix(title, " — Mozilla Firefox", " - Mozilla Firefox");
                case "brave": return TrimSuffix(title, " - Brave");
                case "opera": return TrimSuffix(title, " - Opera");
                case "chromium": return TrimSuffix(title, " - Chromium");
                case "vivaldi": return TrimSuffix(title, " - Vivaldi");
                default: return title;
            }
        }

        private static string StripBrand(string title)
        {
            return TrimSuffix(title, "_哔哩哔哩_bilibili", "_哔哩哔哩", " - 哔哩哔哩直播",
                " - 哔哩哔哩", " - bilibili");
        }

        private static string TrimSuffix(string text, params string[] suffixes)
        {
            foreach (string suffix in suffixes)
                if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return text.Substring(0, text.Length - suffix.Length).TrimEnd();
            return text;
        }

        private static IEnumerable<ISession> WindowsSessions(Stopwatch age)
        {
            if (age.ElapsedMilliseconds >= DeadlineMs) yield break;
            var manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), age);
            foreach (var session in manager.GetSessions()) yield return new WindowsSession(session, age);
        }

        private sealed class WindowsSession : ISession
        {
            private readonly GlobalSystemMediaTransportControlsSession session;
            private readonly Stopwatch age;

            internal WindowsSession(GlobalSystemMediaTransportControlsSession session, Stopwatch age)
            {
                this.session = session;
                this.age = age;
            }

            public string Source { get { return session.SourceAppUserModelId; } }
            public bool CanPause
            {
                get
                {
                    var playback = session.GetPlaybackInfo();
                    return playback != null && playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                        && playback.Controls != null && playback.Controls.IsPauseEnabled;
                }
            }
            public string Title
            {
                get
                {
                    var media = Wait(session.TryGetMediaPropertiesAsync(), age);
                    return media == null ? null : media.Title;
                }
            }
            public void Pause() { Wait(session.TryPauseAsync(), age); }
        }

        // The OS exposes split WinMD files. Use their completion callback directly without an SDK.
        // Only the background worker waits, with one deadline shared by the entire sample.
        private static T Wait<T>(IAsyncOperation<T> operation, Stopwatch age)
        {
            var ready = new TaskCompletionSource<bool>();
            operation.Completed = (op, status) => ready.TrySetResult(true);
            long remaining = DeadlineMs - age.ElapsedMilliseconds;
            if (remaining <= 0 || !ready.Task.Wait((int)remaining))
            {
                operation.Cancel();
                throw new TimeoutException();
            }
            return operation.GetResults();
        }
    }
}
