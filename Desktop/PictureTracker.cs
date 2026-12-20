using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace MarsV
{
    // Only bind a native video overlay to a previously verified viewing page.
    // No browser history or page content is read. All references are session-local.
    internal sealed class PictureTracker
    {
        internal sealed class Source
        {
            internal IntPtr Frame, Overlay;
            internal int Pid;
            internal string Browser, Host, Caption, Title;
            internal AutomationElement Tab;
            internal readonly Stopwatch Seen=Stopwatch.StartNew();

            internal bool IsCurrent()
            {
                try
                {
                    return Tab!=null && Overlay!=IntPtr.Zero && Owner(Frame)==Pid && Owner(Overlay)==Pid &&
                        IsWindowVisible(Overlay) && IsOverlay(Overlay,Pid) &&
                        Tab.Current.ProcessId==Pid && HasMarker(Tab.Current.Name,Title);
                }
                catch (Exception) { return false; }
            }
        }

        Source last, bound;
        Task<Source> search;
        readonly Stopwatch retry=new Stopwatch();

        internal Source Detect(BrowserProbe probe,string host,Reply rules)
        {
            if (rules==null || !rules.Ok || rules.PauseSeconds!=0 || !BrowserProbe.OnInputDesktop())
            {
                last=bound=null;
                return null;
            }
            if (probe.IsPlayer && !String.IsNullOrEmpty(probe.Caption) &&
                (probe.BrowserName=="chrome" || probe.BrowserName=="msedge"))
            {
                if (last!=null && last.Frame==probe.Window && last.Host==host && last.Caption==probe.Caption)
                    last.Seen.Restart();
                else last=new Source {Frame=probe.Window, Pid=probe.ProcessId, Browser=probe.BrowserName,
                    Host=host, Caption=probe.Caption, Title=MediaPause.PageCaption(probe.BrowserName,probe.Caption)};
            }
            if (last!=null && last.Seen.ElapsedMilliseconds>8000) last=null;
            if (search!=null && search.IsCompleted)
            {
                if (search.Status==TaskStatus.RanToCompletion) bound=search.Result;
                search=null;
            }
            if (bound!=null)
            {
                if (rules.Sites.Exists(x=>Engine.Matches(bound.Host,x.Domain)) && bound.IsCurrent()) return bound;
                bound=null;
            }
            if (last!=null && last.Title.Length>=3 && search==null &&
                (!retry.IsRunning || retry.ElapsedMilliseconds>=300))
            {
                retry.Restart();
                var candidate=last;
                search=Task.Run(()=>Find(candidate));
            }
            return null;
        }

        internal static bool HasMarker(string name,string title)
        {
            if (String.IsNullOrEmpty(name) || String.IsNullOrEmpty(title) ||
                !name.StartsWith(title+" - ",StringComparison.Ordinal)) return false;
            string rest=name.Substring(title.Length+3);
            foreach (string marker in new[]{"在画中画模式下播放视频","视频正在“画中画”模式中播放",
                "Video playing in picture-in-picture mode","Playing video in picture-in-picture mode",
                "Playing video in Picture in Picture","正在以畫中畫模式播放影片"})
            {
                if (String.Equals(rest,marker,StringComparison.OrdinalIgnoreCase) ||
                    rest.StartsWith(marker+" - ",StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static Source Find(Source candidate)
        {
            try
            {
                var pid=candidate.Pid;
                if (Owner(candidate.Frame)!=pid) return null;
                var overlays=new List<IntPtr>();
                EnumWindows((h,data)=>{
                    if (IsWindowVisible(h) && Owner(h)==pid && IsOverlay(h,pid)) overlays.Add(h);
                    return true;
                },IntPtr.Zero);
                if (overlays.Count!=1) return null;
                var floating=AutomationElement.FromHandle(overlays[0]);
                if (floating==null || floating.Current.ProcessId!=pid ||
                    floating.FindFirst(TreeScope.Descendants,new PropertyCondition(
                    AutomationElement.ClassNameProperty,"OverlayWindowFrameView"))==null) return null;
                var tab=FindTab(candidate);
                if (tab==null) return null;
                return new Source { Tab=tab, Overlay=overlays[0], Pid=pid, Frame=candidate.Frame,
                    Caption=candidate.Caption, Title=candidate.Title, Host=candidate.Host, Browser=candidate.Browser };
            }
            catch (Exception) { return null; }
        }

        static AutomationElement FindTab(Source candidate)
        {
            var root=AutomationElement.FromHandle(candidate.Frame);
            if (root==null || root.Current.ProcessId!=candidate.Pid) return null;
            var cache=new CacheRequest { TreeFilter=Automation.RawViewCondition, TreeScope=TreeScope.Element };
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.ProcessIdProperty);
            var queue=new Queue<AutomationElement>();
            queue.Enqueue(root);
            var age=Stopwatch.StartNew();
            int left=400;
            using(cache.Activate())
            {
                while (queue.Count>0 && age.ElapsedMilliseconds<1350)
                {
                    foreach (AutomationElement item in queue.Dequeue().FindAll(TreeScope.Children,Condition.TrueCondition))
                    {
                        if (--left<0) return null;
                        var c=item.Cached;
                        if (c.ProcessId!=candidate.Pid) continue;
                        if (c.ControlType==ControlType.Document || c.ControlType==ControlType.Edit) continue;
                        if (c.ClassName=="Tab" || c.ClassName=="EdgeTab")
                        {
                            if (HasMarker(item.Current.Name,candidate.Title)) return item;
                            continue;
                        }
                        if (BrowserProbe.IsContainer(c.ControlType) || c.ControlType==ControlType.Tab ||
                            c.ControlType==ControlType.List || c.ControlType==ControlType.TabItem) queue.Enqueue(item);
                    }
                }
            }
            return null;
        }

        static bool IsOverlay(IntPtr h,int pid)
        {
            if ((GetWindowLong(h,-20)&8)==0 || Owner(h)!=pid) return false;
            var name=new StringBuilder(128);
            GetClassName(h,name,name.Capacity);
            if (!name.ToString().StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal)) return false;
            GetWindowText(h,name,name.Capacity);
            string label=name.ToString().ToLowerInvariant().Replace("-"," ");
            return label=="画中画" || label=="畫中畫" || label=="picture in picture";
        }

        internal static void Stop(Source source,Func<bool> stillBlocked=null)
        {
            if (source==null || !source.IsCurrent()) return;
            MediaPause.Request(source.Browser,source.Caption,source.Host,
                ()=>source.IsCurrent() && (stillBlocked==null || stillBlocked()));
            // WM_CLOSE targets only the associated native video overlay. The original
            // tab stays open when another tab is active. Never switch tabs or focus.
            Task.Run(delegate {
                System.Threading.Thread.Sleep(180);
                if ((stillBlocked==null || stillBlocked()) && source.IsCurrent() && BrowserProbe.OnInputDesktop())
                    PostMessage(source.Overlay,0x10,IntPtr.Zero,IntPtr.Zero);
            });
        }

        static int Owner(IntPtr h) { int pid; GetWindowThreadProcessId(h,out pid); return pid; }
        delegate bool Visit(IntPtr h,IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit,IntPtr data);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder b,int size);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder b,int size);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    }
}
