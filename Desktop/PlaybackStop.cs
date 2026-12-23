using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace MarsV
{
    internal static class PlaybackStop
    {
        const string EmptyPage = "about:blank";
        private static Task navigation;
        private static readonly Stopwatch Last = new Stopwatch();
        private static readonly FullscreenExit Exit = new FullscreenExit();

        // Escape leaves HTML video fullscreen, but not browser (F11) fullscreen.
        // A toggle is safe only on a fresh second observation of the same full-screen
        // document. Do not queue an F11 after the user has switched tabs or been granted time.
        internal sealed class FullscreenExit
        {
            IntPtr window;
            int pid;
            int[] document;
            long started;
            bool toggled;

            internal int Next(IntPtr target,int owner,int[] id,bool fillsScreen,long ms)
            {
                if (target!=window || pid!=owner || document==null || !Automation.Compare(document,id)
                    || ms-started>=2000 || !fillsScreen)
                {
                    window=target;
                    pid=owner;
                    document=fillsScreen ? id : null;
                    started=ms;
                    toggled=false;
                    return 0x1B;
                }
                if (toggled || ms-started<300) return 0;
                toggled=true;
                return 0x7A;
            }

            internal void Reset() { document=null; }
        }
        private static readonly Stopwatch Clock=Stopwatch.StartNew();

        internal static bool Blocked(Site rule,string host,Func<Request,Reply> send)
        {
            if (send==null) send=Channel.Send;
            var state=send(new Request { Action="status" });
            return state!=null && state.Ok && state.PauseSeconds==0 && state.Sites!=null &&
                state.Sites.Exists(s=>s.Id==rule.Id && s.Blocked && Engine.Matches(host,s.Domain)
                    && (!rule.Finished || (s.Finished && s.FinishedAt==rule.FinishedAt)));
        }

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
            Func<bool> stillBlocked, string sampledCaption, AutomationElement toolbar,Func<bool> recheck)
        {
            string caption = Caption(window);
            if (caption.Length == 0 || window != GetForegroundWindow()) return;
            // A foreground tab may have changed while the service processed the finish.
            if ((stillBlocked!=null || bar!=null) && caption!=sampledCaption) return;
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
                    if (stillBlocked!=null && !stillBlocked()) return;
                    if (bar.Current.ControlType==ControlType.Document)
                    {
                        LeaveFullscreen(window,pid,caption,host,bar,age,toolbar,recheck);
                        return;
                    }
                    ReleasePlayer(window,pid,caption,host,bar,age,recheck);
                }
                catch (Exception) { /* A disappeared browser control is not a valid target. */ }
            });
        }

        // Complete the transition without waiting for a second UI tree traversal.
        // Every delayed action requires a fresh service decision and live target.
        static void LeaveFullscreen(IntPtr window,int pid,string caption,string host,
            AutomationElement document,Stopwatch age,AutomationElement toolbar,Func<bool> recheck)
        {
            int[] id=document.GetRuntimeId();
            for (int attempt=0;attempt<2;attempt++)
            {
                if (attempt!=0)
                {
                    Thread.Sleep(310);
                    if (!recheck()) return;
                    age.Restart();
                }
                var frame=BrowserProbe.WindowBounds(window);
                bool full=BrowserProbe.Fullscreen(window,frame);
                if (attempt!=0 && !full) break;
                var current=document.Current;
                object raw;
                if (current.ProcessId!=pid || current.AutomationId!="RootWebArea" || current.IsOffscreen ||
                    !BrowserProbe.CoversWindow(frame,current.BoundingRectangle) ||
                    !document.TryGetCurrentPattern(ValuePattern.Pattern,out raw) ||
                    !PlayerAddress(host,((ValuePattern)raw).Current.Value) ||
                    !Automation.Compare(id,document.GetRuntimeId()) || age.ElapsedMilliseconds>350 ||
                    !Active(window,pid,caption) || !BrowserProbe.OnInputDesktop() ||
                    frame!=BrowserProbe.WindowBounds(window)) return;
                int key=Exit.Next(window,pid,id,full,Clock.ElapsedMilliseconds);
                if (key==0) break;
                int bits=key==0x7A ? 0x00570001 : 0x00010001;
                PostMessage(window,0x100,new IntPtr(key),new IntPtr(bits));
                PostMessage(window,0x101,new IntPtr(key),new IntPtr(bits | unchecked((int)0xc0000000)));
                Last.Reset();
                if (key==0x7A) break;
            }
            if (toolbar==null) return;
            for (int i=0;i<6;i++)
            {
                Thread.Sleep(50);
                if (!Active(window,pid,caption) || !BrowserProbe.OnInputDesktop()) return;
                var frame=BrowserProbe.WindowBounds(window);
                if (BrowserProbe.Fullscreen(window,frame) || toolbar.Current.IsOffscreen ||
                    !BrowserProbe.VisibleBar(frame,toolbar.Current.BoundingRectangle)) continue;
                if (recheck()) ReleasePlayer(window,pid,caption,host,toolbar,Stopwatch.StartNew(),recheck);
                return;
            }
        }

        static void ReleasePlayer(IntPtr window, int pid, string caption, string host, AutomationElement bar,
            Stopwatch age,Func<bool> recheck)
        {
            object raw;
            if (bar.Current.ProcessId != pid || bar.Current.IsOffscreen ||
                !bar.TryGetCurrentPattern(ValuePattern.Pattern,out raw)) return;
            var field = (ValuePattern)raw;
            Exit.Reset();
            if (bar.Current.ControlType!=ControlType.Edit || bar.Current.IsPassword ||
                !BrowserProbe.VisibleBar(BrowserProbe.WindowBounds(window),
                bar.Current.BoundingRectangle) || bar.Current.HasKeyboardFocus ||
                field.Current.IsReadOnly || !PlayerAddress(host,field.Current.Value) ||
                !Active(window,pid,caption) || age.ElapsedMilliseconds > 350) return;
            bar.SetFocus();
            // UIA can return from SetFocus after the old sample deadline. A focused
            // omnibox is deliberately ignored on the next pass. Revalidate here.
            if (age.ElapsedMilliseconds>450)
            {
                if (!recheck()) return;
                age.Restart();
            }
            if (!bar.Current.HasKeyboardFocus || bar.Current.IsOffscreen || !BrowserProbe.OnInputDesktop() ||
                !PlayerAddress(host,field.Current.Value) || !Active(window,pid,caption) ||
                age.ElapsedMilliseconds>450) return;
            field.SetValue(EmptyPage);
            if (age.ElapsedMilliseconds>550 && !recheck()) return;
            if (!bar.Current.HasKeyboardFocus || field.Current.Value != EmptyPage ||
                !Active(window,pid,caption) || !BrowserProbe.OnInputDesktop()) return;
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
