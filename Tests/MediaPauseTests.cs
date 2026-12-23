using System;
using System.Diagnostics;

namespace MarsV
{
    // Pure selection tests. Never request a real media session manager.
    internal static class MediaPauseTests
    {
        private const string Caption = "星空旅行 第三集_哔哩哔哩_bilibili - Google Chrome";
        private const string Video = "星空旅行 第三集";

        private sealed class Fake : MediaPause.ISession
        {
            internal string First = Video, Next = Video, App = "chrome.exe";
            internal int Reads, Pauses;
            internal bool Playing = true;
            public string Source { get { return App; } }
            public bool CanPause { get { return Playing; } }
            public string Title { get { return ++Reads == 1 ? First : Next; } }
            public void Pause() { Pauses++; }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("MediaPause test failed: " + message);
        }

        private static void Match(string browser, string window, string host, params Fake[] sessions)
        {
            MediaPause.PauseMatching(sessions, browser, window, host, Stopwatch.StartNew());
        }

        public static void Run(string tempDirectory)
        {
            CheckCaptions();
            CheckAuthorization();
            CheckVoluntaryFinish();
            var other = new Fake { App = "player.exe" };
            var edge = new Fake { App = "MSEdge" };
            var paused = new Fake { Playing = false };
            var unrelated = new Fake { First = Video + " 特别篇" };
            var target = new Fake();
            Match("chrome", Caption, "www.bilibili.com", other, edge, paused, unrelated, target);
            Check(target.Pauses == 1 && target.Reads == 2, "verify the matching session twice");
            Check(other.Reads == 0 && edge.Reads == 0 && paused.Reads == 0, "skip unrelated metadata");
            Check(other.Pauses + edge.Pauses + paused.Pauses + unrelated.Pauses == 0, "no collateral pause");

            var first = new Fake();
            var second = new Fake { App = "Google.Chrome" };
            Match("chrome", Caption, "bilibili.com", first, second);
            Check(first.Pauses + second.Pauses == 0, "ambiguous matching sessions");
            var switched = new Fake { Next = "不同的视频" };
            Match("chrome", Caption, "bilibili.com", switched);
            Check(switched.Pauses == 0, "tab changed during verification");

            Match("msedge", Video + "_哔哩哔哩_bilibili - 个人 - Microsoft\u200b Edge", "bilibili.com", edge);
            Check(edge.Pauses == 1, "Edge app ID and profile caption");
            var firefox = new Fake { App = "firefox.exe" };
            Match("firefox", Video + " — Mozilla Firefox", "example.org", firefox);
            Check(firefox.Pauses == 1, "exact title for another restricted domain");
            var fakeBrowser = new Fake { App = "NotChrome.exe" };
            Match("chrome", Caption, "bilibili.com", fakeBrowser);
            Check(fakeBrowser.Reads == 0 && fakeBrowser.Pauses == 0, "no fuzzy source matching");
            var wrongDomain = new Fake();
            Match("chrome", Caption, "notbilibili.com", wrongDomain);
            Match("chrome", Caption, "bilibili.com.example.org", wrongDomain);
            Check(wrongDomain.Pauses == 0, "site-specific normalization only on the target domain");
            var missing = new Fake { First = null };
            Match("chrome", Caption, "bilibili.com", missing);
            Match("chrome", null, "bilibili.com", missing);
            Check(missing.Pauses == 0, "missing title");
            var generic = new Fake { First = "直播", Next = "直播" };
            Match("chrome", "直播 - Google Chrome", "bilibili.com", generic);
            Check(generic.Pauses == 0, "very short ambiguous title");
        }

        private static void CheckCaptions()
        {
            const string page = "MarsV Playback Test";
            const string branded = "MiXeD 深空 - 第一集_哔哩哔哩_bilibili";
            foreach (string ending in new[] {
                " - 用户配置 1 - Microsoft\u200b Edge", " 和另外 1 个页面 - 用户配置 1 - Microsoft\u200b Edge",
                "和另外 20 个页面 - 用户配置 12 - Microsoft Edge", " and 1 more page - Profile 1 - Microsoft Edge",
                " and 10 more pages - Personal - Microsoft Edge", " - InPrivate - Microsoft Edge",
                " - Microsoft Edge InPrivate", " - Microsoft Edge (InPrivate)"
            }) Check(MediaPause.PageCaption("msedge.exe", page + ending) == page, "Edge browser suffix");
            foreach (string ending in new[] {
                " - Google Chrome", " - Google Chrome（无痕式）", " - Google Chrome (Incognito)",
                " - Incognito - Google Chrome", " and 1 other tab - Google Chrome",
                " and 22 other tabs - Person 1 - Google Chrome", " 和另外 2 个标签页 - 个人资料 1 - Google Chrome"
            }) Check(MediaPause.PageCaption("Chrome", branded + ending) == branded, "Chrome preserves site branding and case");
            foreach (string original in new[] {
                "MiXeD - 自定义配置", "标题 - 用户配置 X", "标题和另外 0 个页面", "标题和另外 1 个页面的故事",
                "Title and 1 other tabs", "Title and 2 comments", "Microsoft\u200b Edge - 新闻",
                "MarsV - 用户配置 3 修改版"
            }) Check(MediaPause.PageCaption("msedge", original + " - Microsoft Edge") == original, "keep uncertain text");
            Check(MediaPause.PageCaption("msedge", "Title and 2 more pages") == "Title and 2 more pages",
                "no count removal without product suffix");
            Check(MediaPause.PageCaption("chrome", page + " - Microsoft Edge") == page + " - Microsoft Edge",
                "do not strip another browser's decoration");
            var target = new Fake { App = "msedge.exe", First = page, Next = page };
            Match("msedge", page + " 和另外 1 个页面 - 用户配置 1 - Microsoft\u200b Edge", "demo.marsv.test", target);
            Check(target.Pauses == 1, "observed Edge caption matches media");
        }

        private static void CheckAuthorization()
        {
            var target = new Fake();
            int checks = 0;
            MediaPause.PauseMatching(new[] { target }, "chrome", Caption, "bilibili.com", Stopwatch.StartNew(),
                delegate
                {
                    checks++;
                    Check(target.Reads == 2 && target.Pauses == 0, "validate after both reads, immediately before pause");
                    return false;
                });
            Check(checks == 1 && target.Pauses == 0, "new authorization cancels pending pause");
            MediaPause.PauseMatching(new[] { target }, "chrome", Caption, "bilibili.com", Stopwatch.StartNew(),
                delegate { checks++; return true; });
            Check(checks == 2 && target.Pauses == 1, "still blocked after metadata retrieval");
        }

        private static void CheckVoluntaryFinish()
        {
            const string host = "www.bilibili.com";
            var site = new Site { Id="watched", Domain="bilibili.com", Seconds=20, Minutes=1 };
            var state = new Reply { Ok=true, Day="20261220", Sites=new System.Collections.Generic.List<Site> { site },
                Rewards=new RewardState { FinishedToday=true } };
            var viewer = new PlaybackStop.Viewer { SiteId=site.Id, Host=host, Day=state.Day };
            Check(viewer.PendingFinish(state)==null, "a daily flower alone cannot trigger background pause");
            site.Blocked=true;
            Check(PlaybackStop.Blocked(site,host,r=>state),"expiry still in force");
            Check(!PlaybackStop.Blocked(site,"example.org",r=>state),"different website during transition");
            Check(!PlaybackStop.Blocked(site,host,r=>null),"missing status during transition");
            Check(viewer.PendingFinish(state)==null, "natural expiry does not promote a background tab");
            site.Finished=true;
            site.FinishedAt=site.Seconds;
            Check(viewer.PendingFinish(state)==site, "explicit finish selects the previously watched site");
            Check(PlaybackStop.FinishedRule(state,"other",host)==null, "different site ID");
            Check(PlaybackStop.FinishedRule(state,site.Id,"bilibili.com.example.org")==null, "different domain");
            state.PauseSeconds=10;
            Check(!PlaybackStop.Blocked(site,host,r=>state),"pause during fullscreen exit");
            Check(viewer.PendingFinish(state)==null, "parent suspended monitoring");
            state.PauseSeconds=0;
            state.Ok=false;
            Check(viewer.PendingFinish(state)==null, "no valid confirmation from service");
            state.Ok=true;
            var target = new Fake();
            MediaPause.PauseMatching(new[] { target }, "chrome", Caption, host, Stopwatch.StartNew(), delegate
            {
                Check(RewardState.AddTime(site,1)==null, "grant during pending pause");
                site.Blocked=false;
                return viewer.PendingFinish(state)!=null;
            });
            Check(target.Pauses==0 && site.LimitSeconds-site.Seconds==60, "grant cancels the old pause and restores one minute");
            Check(!PlaybackStop.Blocked(site,host,r=>state),"grant cancels fullscreen exit");
            site.Seconds+=4;
            site.FinishedAt=site.Seconds;
            site.Finished=site.Blocked=true;
            MediaPause.PauseMatching(new[] { target }, "chrome", Caption, host, Stopwatch.StartNew(),
                ()=>viewer.PendingFinish(state)!=null);
            Check(target.Pauses==1, "another finish after an authorized extension");
            state.Day="20261221";
            Check(viewer.PendingFinish(state)==null, "do not reuse yesterday's viewer");
        }
    }
}
