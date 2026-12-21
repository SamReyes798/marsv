using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Screen = System.Windows.Forms.Screen;

namespace MarsV
{
    // Each verified window keeps its own cover while the user switches windows.
    // No background tab enumeration, foreground activation or global topmost window.
    internal sealed class WindowCovers
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,int command);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Bounds rect);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int process);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr behind,
            int x,int y,int cx,int cy,uint flags);

        sealed class Entry
        {
            internal readonly UsageWindow Notice=new UsageWindow(true);
            internal readonly Stopwatch Verified=Stopwatch.StartNew();
            internal string SiteId, Domain;
            internal int Pid;

            internal Entry()
            {
                Notice.SourceInitialized+=delegate {
                    // EnsureHandle creates the HWND before WPF attaches its visual tree.
                    HwndSource.FromHwnd(new WindowInteropHelper(Notice).Handle).AddHook(NoActivate);
                };
            }
        }

        readonly Dictionary<IntPtr,Entry> entries=new Dictionary<IntPtr,Entry>();

        static IntPtr NoActivate(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            if (msg!=0x21) return IntPtr.Zero; // WM_MOUSEACTIVATE
            handled=true;
            return new IntPtr(4); // MA_NOACTIVATEANDEAT
        }

        internal void Update(IntPtr browser,int pid,string host,Reply rules)
        {
            IntPtr front=GetForegroundWindow();
            bool active=rules.Ok && rules.PauseSeconds==0;
            bool confirmed=browser!=IntPtr.Zero && browser==front && pid>0 && !String.IsNullOrEmpty(host);
            var match=active && confirmed ? rules.Sites.Find(s=>s.Blocked && Engine.Matches(host,s.Domain)) : null;
            Entry current;
            if (match!=null)
            {
                if (!entries.TryGetValue(browser,out current)) entries.Add(browser,current=new Entry());
                current.Pid=pid;
                current.SiteId=match.Id;
                current.Domain=match.Domain;
                current.Verified.Restart();
            }
            foreach (var pair in entries.ToArray())
            {
                var target=pair.Key;
                var entry=pair.Value;
                int owner;
                // An unloaded video may briefly show a blank document. A verified
                // switch to another site, a grant or a pause releases it immediately.
                bool left=target==front && match==null && (confirmed || entry.Verified.ElapsedMilliseconds>=3500);
                if (!active || left || GetWindowThreadProcessId(target,out owner)==0 || owner!=entry.Pid ||
                    !rules.Sites.Any(s=>s.Id==entry.SiteId && s.Domain==entry.Domain && s.Blocked))
                {
                    entry.Notice.Close();
                    entries.Remove(target);
                    continue;
                }
                var notice=entry.Notice;
                Bounds box;
                if (!IsWindowVisible(target) || IsIconic(target) || !GetWindowRect(target,out box) ||
                    box.Right<=box.Left || box.Bottom<=box.Top)
                {
                    if (notice.IsVisible) notice.Hide();
                    continue;
                }
                notice.Paint(rules);
                Position(notice,target,box);
            }
        }

        static void Position(UsageWindow notice,IntPtr target,Bounds box)
        {
            int width=box.Right-box.Left, height=box.Bottom-box.Top;
            var screen=Screen.FromHandle(target).Bounds;
            bool full=box.Left==screen.Left && box.Top==screen.Top && width==screen.Width && height==screen.Height;
            var handle=new WindowInteropHelper(notice).EnsureHandle();
            var transform=HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice;
            int inset=full ? 0 : Math.Min((int)Math.Round(78*transform.M22),height/4);
            // Leave the toolbar available. Balance its height below the card, inside
            // the opaque cover, so the card is centered on the whole browser.
            var card=(Viewbox)notice.Content;
            card.Margin=new Thickness(0,0,0,inset/transform.M22);
            if (!notice.IsVisible)
            {
                notice.Left=box.Left/transform.M11;
                notice.Top=(box.Top+inset)/transform.M22;
                notice.Width=width/transform.M11;
                notice.Height=(height-inset)/transform.M22;
                notice.Show();
            }
            const uint noActivate=0x10, noZOrder=0x04;
            IntPtr above=GetWindow(target,3); // GW_HWNDPREV
            SetWindowPos(handle,above,box.Left,box.Top+inset,width,height-inset,
                noActivate | (above==handle ? noZOrder : 0));
        }
    }
}
