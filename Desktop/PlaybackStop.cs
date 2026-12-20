using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace MarsV
{
    internal static class PlaybackStop
    {
        const string EmptyPage = "about:blank";
        private static Task navigation;
        private static readonly Stopwatch Last = new Stopwatch();

        internal static Site FinishedRule(Reply state,string id,string host)
        {
            if (state==null || !state.Ok || state.PauseSeconds!=0 || state.Sites==null) return null;
            return state.Sites.Find(s=>s.Id==id && s.Finished && s.Blocked && Engine.Matches(host,s.Domain));
        }

        internal static Func<bool> FinishCheck(Site rule,string host,Func<Request,Reply> send=null)
        {
            if (!rule.Finished) return null;
            if (send==null) send=Channel.Send;
            return delegate {
                var fresh=FinishedRule(send(new Request { Action="status" }),rule.Id,host);
                return fresh!=null && fresh.FinishedAt==rule.FinishedAt;
            };
        }

        // Retain only the last foreground player verified by BrowserProbe. A background
        // viewer is eligible for a targeted media pause, never for navigation or input.
        internal sealed class Viewer
        {
            internal IntPtr Window;
            internal int Pid;
            internal string SiteId, Host, Browser, Title, Day;
            internal AutomationElement Control;
            readonly Stopwatch attempts=new Stopwatch();
            int finishedAt;

            internal bool SameWindow()
            {
                int owner;
                return GetWindowThreadProcessId(Window,out owner)!=0 && owner==Pid &&
                    Caption(Window)==Title;
            }

            bool SamePlayer()
            {
                if (!BrowserProbe.OnInputDesktop() || !SameWindow() || Control==null) return false;
                var current=Control.Current;
                if (current.ProcessId!=Pid || current.IsOffscreen || current.IsPassword) return false;
                bool document=current.ControlType==ControlType.Document;
                if (document ? current.AutomationId!="RootWebArea" :
                    current.ControlType!=ControlType.Edit || current.HasKeyboardFocus) return false;
                object value;
                if (!Control.TryGetCurrentPattern(ValuePattern.Pattern,out value)) return false;
                string url=((ValuePattern)value).Current.Value;
                return BrowserProbe.ParseHost(url,document)==Host && PlayerAddress(Host,url) &&
                    !Control.Current.IsOffscreen && SameWindow();
            }

            internal Site PendingFinish(Reply state)
            {
                Site rule=FinishedRule(state,SiteId,Host);
                if (rule==null || Day!=state.Day) { attempts.Reset(); return null; }
                // A grant keeps the daily flower but reopens the site. A new finish
                // has a new usage checkpoint even if the grant fell between samples.
                if (!attempts.IsRunning || finishedAt!=rule.FinishedAt)
                {
                    finishedAt=rule.FinishedAt;
                    attempts.Restart();
                }
                return attempts.ElapsedMilliseconds<3500 ? rule : null;
            }

            internal void TryFinish(Reply state,Func<Request,Reply> send=null)
            {
                Site rule=PendingFinish(state);
                if (rule==null) return;
                Func<bool> stillBlocked=FinishCheck(rule,Host,send);
                MediaPause.Request(Browser,Title,Host,()=>SamePlayer() && stillBlocked());
            }
        }

        // Recognise only dedicated viewing pages. Never navigate an editor, a search
        // page or a different site merely because its query contains a video URL.
        internal static bool PlayerAddress(string host, string text)
        {
            if (String.IsNullOrEmpty(host) || String.IsNullOrEmpty(text)) return false;
            if (!SiteRules.Contains(host,"bilibili.com") && !SiteRules.Contains(host,"youtube.com")) return false;
            Uri url;
            if (!text.StartsWith("https://",StringComparison.OrdinalIgnoreCase) &&
                !text.StartsWith("http://",StringComparison.OrdinalIgnoreCase)) text = "https://" + text;
            if (!Uri.TryCreate(text,UriKind.Absolute,out url) || url.UserInfo.Length != 0 ||
                !String.Equals(url.Host.TrimEnd('.'),host,StringComparison.OrdinalIgnoreCase)) return false;
            string path = url.AbsolutePath;
            foreach (string prefix in new[]{"/zh-Hans/","/zh-Hant/","/zh-CN/","/zh-TW/","/en/"})
                if (path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                {
                    path = path.Substring(prefix.Length-1);
                    break;
                }
            if (host == "live.bilibili.com") return path.Length > 1 && Char.IsDigit(path[1]);
            if (host == "player.bilibili.com") return path == "/player.html";
            if (SiteRules.Contains(host,"youtube.com"))
                return path == "/watch" || path.StartsWith("/shorts/") || path.StartsWith("/live/");
            return path.StartsWith("/video/") || path.StartsWith("/bangumi/play/") ||
                path.StartsWith("/cheese/play/") || path.StartsWith("/list/") || path.StartsWith("/festival/");
        }

        internal static void Apply(IntPtr window, int pid, string browser, string host, AutomationElement bar,
            Func<bool> stillBlocked, string sampledCaption)
        {
            string caption = Caption(window);
            if (caption.Length == 0 || window != GetForegroundWindow()) return;
            // A foreground tab may have changed while the service processed the finish.
            if (stillBlocked!=null && caption!=sampledCaption) return;
            // Session pause also works when the toolbar is hidden or full-screen.
            MediaPause.Request(browser,caption,host,stillBlocked);
            if (bar == null || (navigation != null && !navigation.IsCompleted) ||
                (Last.IsRunning && Last.ElapsedMilliseconds < 900)) return;
            Last.Restart();
            // Removing the original player prevents both cached playback and media-key resume.
            // Never use global keystrokes, clipboard access or close a browser window.
            var age = Stopwatch.StartNew();
            navigation = Task.Run(delegate {
                try
                {
                    if (stillBlocked==null || stillBlocked()) ReleasePlayer(window,pid,caption,host,bar,age);
                }
                catch (Exception) { /* A disappeared browser control is not a valid target. */ }
            });
        }

        static void ReleasePlayer(IntPtr window, int pid, string caption, string host, AutomationElement bar, Stopwatch age)
        {
            object raw;
            if (bar.Current.ProcessId != pid || bar.Current.IsOffscreen ||
                !bar.TryGetCurrentPattern(ValuePattern.Pattern,out raw)) return;
            var field = (ValuePattern)raw;
            if (bar.Current.ControlType == ControlType.Document)
            {
                // Full-screen playback hides the address bar. Exit that mode only for the
                // confirmed document filling the window. The next sample rechecks its URL.
                var frame = AutomationElement.FromHandle(window).Current.BoundingRectangle;
                var page = bar.Current.BoundingRectangle;
                if (!frame.IsEmpty && !page.IsEmpty && page.Height >= frame.Height - 16 &&
                    page.Width >= frame.Width - 16 && PlayerAddress(host,field.Current.Value) &&
                    age.ElapsedMilliseconds <= 350 && Active(window,pid,caption))
                {
                    PostMessage(window,0x100,new IntPtr(27),new IntPtr(0x00010001));
                    PostMessage(window,0x101,new IntPtr(27),new IntPtr(0xc0010001));
                    Last.Reset();
                }
                return;
            }
            if (bar.Current.HasKeyboardFocus || field.Current.IsReadOnly || !PlayerAddress(host,field.Current.Value) ||
                !Active(window,pid,caption) || age.ElapsedMilliseconds > 350) return;
            bar.SetFocus();
            if (!bar.Current.HasKeyboardFocus || !PlayerAddress(host,field.Current.Value) ||
                !Active(window,pid,caption) || age.ElapsedMilliseconds > 450) return;
            field.SetValue(EmptyPage);
            if (!bar.Current.HasKeyboardFocus || field.Current.Value != EmptyPage ||
                !Active(window,pid,caption) || age.ElapsedMilliseconds > 550) return;
            // Submit exclusively to the rechecked browser window, never to the global input queue.
            PostMessage(window,0x100,new IntPtr(13),new IntPtr(0x001c0001));
            PostMessage(window,0x101,new IntPtr(13),new IntPtr(0xc01c0001));
        }

        static string Caption(IntPtr window)
        {
            var text = new StringBuilder(2049);
            GetWindowText(window,text,text.Capacity);
            return text.ToString();
        }

        static bool Active(IntPtr window, int pid, string caption)
        {
            int current;
            return window == GetForegroundWindow() && GetWindowThreadProcessId(window,out current) != 0
                && current == pid && Caption(window) == caption &&
                GetAsyncKeyState(0x11) >= 0 && GetAsyncKeyState(0x12) >= 0 && GetAsyncKeyState(0x10) >= 0;
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w,StringBuilder text,int capacity);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w,uint msg,IntPtr key,IntPtr flags);
    }
}
